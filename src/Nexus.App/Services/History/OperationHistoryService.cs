// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using Nexus.Operations.History;
using System.IO;
using System.Runtime.CompilerServices;
using Windows.Storage;

namespace Files.App.Services.History
{
	/// <summary>
	/// Keeps the journal of every file operation done in NEXUS, undoes any of them, and keeps file versions.
	/// </summary>
	public sealed class OperationHistoryService
	{
		private const string KeepDeletedSetting = "NEXUS.History.KeepDeletedFiles";

		/// <summary>Files deleted for good are kept only if they are this small, and only this many per delete.</summary>
		private const long MaxDeletedFileSize = 50L * 1024 * 1024;
		private const int MaxDeletedFilesPerOperation = 200;

		private readonly ConditionalWeakTable<IStorageHistory, StrongBox<Guid>> _ids = new();

		public OperationHistoryService()
		{
			var root = ApplicationData.Current.LocalFolder.Path;
			Journal = new OperationJournal(Path.Combine(root, "History", "journal.jsonl"));
			Versions = new VersionStore(Path.Combine(root, "Versions"));
			_ = Task.Run(() =>
			{
				try
				{
					Journal.Load();
					Versions.Prune();
				}
				catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
				{
					App.Logger.LogInformation(ex, "Could not load the operation history");
				}
			});
		}

		public OperationJournal Journal { get; }

		public VersionStore Versions { get; }

		/// <summary>Keep a copy of the files deleted for good, so they can be brought back. Off by default.</summary>
		public bool KeepDeletedFiles
		{
			get => ApplicationData.Current.LocalSettings.Values[KeepDeletedSetting] is true;
			set => ApplicationData.Current.LocalSettings.Values[KeepDeletedSetting] = value;
		}

		/// <summary>Adds an operation that the app registered for undo.</summary>
		public void Record(IStorageHistory history)
		{
			if (ToKind(history.OperationType) is not { } kind)
				return;

			var entry = new JournalEntry
			{
				Kind = kind,
				Sources = ToItems(history.Source),
				Destinations = ToItems(history.Destination),
			};

			_ids.AddOrUpdate(history, new StrongBox<Guid>(entry.Id));
			Try(() => Journal.Add(entry));
		}

		/// <summary>Adds a delete that cannot be undone.</summary>
		public void RecordPermanentDelete(IEnumerable<IStorageItemWithPath> items)
			=> Try(() => Journal.Add(new JournalEntry { Kind = JournalKind.Delete, Sources = ToItems(items.ToList()) }));

		/// <summary>Called when Ctrl+Z or Ctrl+Y undid or redid an operation.</summary>
		public void SetUndone(IStorageHistory history, bool undone)
		{
			if (_ids.TryGetValue(history, out var id))
				Try(() => Journal.MarkUndone(id.Value, undone));
		}

		/// <summary>Tells whether the operation was already undone from the history window.</summary>
		public bool IsUndone(IStorageHistory history)
			=> _ids.TryGetValue(history, out var id) && Journal.Entries.FirstOrDefault(entry => entry.Id == id.Value)?.IsUndone == true;

		/// <summary>Undoes any operation of the journal, using the active tab.</summary>
		public async Task<ReturnResult> UndoAsync(JournalEntry entry)
		{
			if (JournalUndo.Check(entry) != UndoAvailability.Available)
				return ReturnResult.Failed;

			var shellPage = Ioc.Default.GetRequiredService<IContentPageContext>().ShellPage;
			if (shellPage is null || ToOperationType(entry.Kind) is not { } type)
				return ReturnResult.Failed;

			var history = new StorageHistory(type, ToStorageItems(entry.Sources), ToStorageItems(entry.Destinations));

			// Not disposed: it shares the tab's file system helpers.
			var operations = new StorageHistoryOperations(shellPage, CancellationToken.None);
			var result = await operations.Undo(history);
			if (result is ReturnResult.Success or ReturnResult.InProgress)
				Try(() => Journal.MarkUndone(entry.Id));

			return result;
		}

		/// <summary>Keeps a copy of files before they are deleted for good, if the user asked for it.</summary>
		public async Task KeepBeforeDeleteAsync(IEnumerable<IStorageItemWithPath> items)
		{
			if (!KeepDeletedFiles)
				return;

			var files = items
				.Where(item => item.ItemType == FilesystemItemType.File && !string.IsNullOrEmpty(item.Path))
				.Select(item => item.Path)
				.Take(MaxDeletedFilesPerOperation)
				.ToList();

			await Task.Run(() =>
			{
				foreach (var path in files)
				{
					try
					{
						var info = new FileInfo(path);
						if (info.Exists && info.Length <= MaxDeletedFileSize)
							Versions.Save(path, VersionReason.BeforeDelete);
					}
					catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
					{
						App.Logger.LogInformation(ex, "Could not keep a copy of {Path}", path);
					}
				}

				Versions.Prune();
			});
		}

		private static void Try(Action action)
		{
			try
			{
				action();
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				App.Logger.LogInformation(ex, "Could not write the operation history");
			}
		}

		private static List<JournalItem> ToItems(IList<IStorageItemWithPath>? items)
			=> items?
				.Where(item => item is not null && !string.IsNullOrEmpty(item.Path))
				.Select(item => new JournalItem(item.Path, item.ItemType == FilesystemItemType.Directory))
				.ToList() ?? [];

		private static List<IStorageItemWithPath> ToStorageItems(IReadOnlyList<JournalItem> items)
			=> items.Select(item => StorageHelpers.FromPathAndType(item.Path, item.IsFolder ? FilesystemItemType.Directory : FilesystemItemType.File)).ToList();

		private static JournalKind? ToKind(FileOperationType type)
			=> type switch
			{
				FileOperationType.CreateNew => JournalKind.Create,
				FileOperationType.CreateLink => JournalKind.CreateLink,
				FileOperationType.Rename => JournalKind.Rename,
				FileOperationType.Copy => JournalKind.Copy,
				FileOperationType.Move => JournalKind.Move,
				FileOperationType.Extract => JournalKind.Extract,
				FileOperationType.Recycle => JournalKind.Recycle,
				FileOperationType.Restore => JournalKind.Restore,
				FileOperationType.Delete => JournalKind.Delete,
				_ => null,
			};

		private static FileOperationType? ToOperationType(JournalKind kind)
			=> kind switch
			{
				JournalKind.Create => FileOperationType.CreateNew,
				JournalKind.CreateLink => FileOperationType.CreateLink,
				JournalKind.Rename => FileOperationType.Rename,
				JournalKind.Copy => FileOperationType.Copy,
				JournalKind.Move => FileOperationType.Move,
				JournalKind.Extract => FileOperationType.Extract,
				JournalKind.Recycle => FileOperationType.Recycle,
				JournalKind.Restore => FileOperationType.Restore,
				_ => null,
			};
	}
}
