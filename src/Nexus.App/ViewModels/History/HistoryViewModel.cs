// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Services.History;
using Microsoft.Extensions.Logging;
using Nexus.Operations.History;
using System.Collections.ObjectModel;
using System.IO;
using Windows.Storage;
using Windows.System;

namespace Files.App.ViewModels.History
{
	/// <summary>
	/// View model of the NEXUS history window: journal of operations and file versions.
	/// </summary>
	public sealed partial class HistoryViewModel : ObservableObject, IDisposable
	{
		private readonly OperationHistoryService _service;
		private readonly Microsoft.UI.Dispatching.DispatcherQueue _dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
		private CancellationTokenSource? _refresh;

		public HistoryViewModel(OperationHistoryService service)
		{
			_service = service;
			_service.Journal.Changed += Journal_Changed;
			_ = RefreshEntriesAsync();
			_ = RefreshVersionsAsync();
		}

		public ObservableCollection<HistoryEntryItem> Entries { get; } = [];

		public ObservableCollection<VersionedFileItem> Files { get; } = [];

		public ObservableCollection<FileVersionItem> Versions { get; } = [];

		public IReadOnlyList<string> KindNames { get; } =
		[
			Strings.HistoryFilterAll.GetLocalizedResource(),
			Strings.HistoryFilterCopyMove.GetLocalizedResource(),
			Strings.HistoryFilterRename.GetLocalizedResource(),
			Strings.HistoryFilterDelete.GetLocalizedResource(),
			Strings.HistoryFilterCreate.GetLocalizedResource(),
		];

		private string _SearchText = string.Empty;
		public string SearchText
		{
			get => _SearchText;
			set
			{
				if (SetProperty(ref _SearchText, value))
					_ = RefreshEntriesAsync();
			}
		}

		private int _KindIndex;
		public int KindIndex
		{
			get => _KindIndex;
			set
			{
				if (SetProperty(ref _KindIndex, value))
					_ = RefreshEntriesAsync();
			}
		}

		private string _StatusText = string.Empty;
		public string StatusText
		{
			get => _StatusText;
			private set => SetProperty(ref _StatusText, value);
		}

		private bool _IsEmpty;
		public bool IsEmpty
		{
			get => _IsEmpty;
			private set => SetProperty(ref _IsEmpty, value);
		}

		private bool _HasNoVersions;
		public bool HasNoVersions
		{
			get => _HasNoVersions;
			private set => SetProperty(ref _HasNoVersions, value);
		}

		private VersionedFileItem? _SelectedFile;
		public VersionedFileItem? SelectedFile
		{
			get => _SelectedFile;
			set
			{
				if (SetProperty(ref _SelectedFile, value))
					LoadVersions();
			}
		}

		public bool KeepDeletedFiles
		{
			get => _service.KeepDeletedFiles;
			set
			{
				if (_service.KeepDeletedFiles != value)
				{
					_service.KeepDeletedFiles = value;
					OnPropertyChanged();
				}
			}
		}

		public async Task UndoAsync(HistoryEntryItem item)
		{
			var result = await _service.UndoAsync(item.Entry);
			StatusText = result is ReturnResult.Success or ReturnResult.InProgress
				? string.Format(Strings.HistoryUndoDone.GetLocalizedResource(), item.Summary)
				: result is ReturnResult.Cancelled ? string.Empty : Strings.HistoryUndoFailed.GetLocalizedResource();

			await RefreshEntriesAsync();
		}

		public Task OpenLocationAsync(HistoryEntryItem item)
			=> item.Location is { Length: > 0 } folder && Directory.Exists(folder)
				? NavigationHelpers.OpenPathInNewTab(folder, true)
				: Task.CompletedTask;

		public void ClearJournal()
		{
			_service.Journal.Clear();
			StatusText = string.Empty;
		}

		public async Task RestoreAsync(FileVersionItem item)
		{
			try
			{
				await Task.Run(() => _service.Versions.Restore(item.Version));
				StatusText = string.Format(Strings.HistoryVersionRestored.GetLocalizedResource(), Path.GetFileName(item.Version.OriginalPath));
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				App.Logger.LogInformation(ex, "Could not restore a version");
				StatusText = string.Format(Strings.HistoryVersionFailed.GetLocalizedResource(), ex.Message);
			}

			await RefreshVersionsAsync();
		}

		/// <summary>Opens a copy of the version, so the kept copy is never changed.</summary>
		public async Task OpenVersionAsync(FileVersionItem item)
		{
			try
			{
				var folder = Path.Combine(Path.GetTempPath(), "NEXUS", "Versions");
				Directory.CreateDirectory(folder);
				var name = $"{Path.GetFileNameWithoutExtension(item.Version.OriginalPath)} ({item.Version.SavedUtc.ToLocalTime():yyyy-MM-dd HH-mm-ss}){Path.GetExtension(item.Version.OriginalPath)}";
				var copy = Path.Combine(folder, name);
				File.Copy(item.Version.StoredPath, copy, true);
				await Launcher.LaunchFileAsync(await StorageFile.GetFileFromPathAsync(copy));
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				StatusText = string.Format(Strings.HistoryVersionFailed.GetLocalizedResource(), ex.Message);
			}
		}

		public async Task DeleteVersionAsync(FileVersionItem item)
		{
			try
			{
				await Task.Run(() => _service.Versions.Delete(item.Version));
			}
			catch (Exception ex)
			{
				StatusText = string.Format(Strings.HistoryVersionFailed.GetLocalizedResource(), ex.Message);
			}

			await RefreshVersionsAsync();
		}

		public Task OpenFileFolderAsync(VersionedFileItem item)
			=> Directory.Exists(item.Folder) ? NavigationHelpers.OpenPathInNewTab(item.Folder, true) : Task.CompletedTask;

		public async Task RefreshVersionsAsync()
		{
			var selected = SelectedFile?.File.OriginalPath;
			IReadOnlyList<VersionedFile> all;
			try
			{
				all = await Task.Run(_service.Versions.GetAll);
			}
			catch (Exception ex)
			{
				App.Logger.LogInformation(ex, "Could not read the saved versions");
				return;
			}

			Files.Clear();
			foreach (var file in all)
				Files.Add(new VersionedFileItem(file));

			HasNoVersions = Files.Count == 0;
			SelectedFile = Files.FirstOrDefault(file => string.Equals(file.File.OriginalPath, selected, StringComparison.OrdinalIgnoreCase)) ?? Files.FirstOrDefault();
			LoadVersions();
		}

		private void LoadVersions()
		{
			Versions.Clear();
			if (SelectedFile is null)
				return;

			foreach (var version in SelectedFile.File.Versions)
				Versions.Add(new FileVersionItem(version));
		}

		private void Journal_Changed(object? sender, EventArgs e)
			=> _dispatcher.TryEnqueue(() => _ = RefreshEntriesAsync());

		private async Task RefreshEntriesAsync()
		{
			_refresh?.Cancel();
			var cancellation = _refresh = new CancellationTokenSource();
			var text = SearchText;
			var kind = KindIndex;

			try
			{
				await Task.Delay(100, cancellation.Token);
				var items = await Task.Run(() => _service.Journal.Entries
					.Where(entry => MatchesKind(entry.Kind, kind) && JournalUndo.Matches(entry, text))
					.Take(500)
					.Select(entry => new HistoryEntryItem(entry, JournalUndo.Check(entry)))
					.ToList(), cancellation.Token);

				if (cancellation.IsCancellationRequested)
					return;

				Entries.Clear();
				foreach (var item in items)
					Entries.Add(item);

				IsEmpty = Entries.Count == 0;
			}
			catch (OperationCanceledException)
			{
			}
			catch (Exception ex)
			{
				App.Logger.LogInformation(ex, "Could not read the operation history");
			}
		}

		private static bool MatchesKind(JournalKind kind, int filter)
			=> filter switch
			{
				1 => kind is JournalKind.Copy or JournalKind.Move or JournalKind.Extract,
				2 => kind is JournalKind.Rename,
				3 => kind is JournalKind.Recycle or JournalKind.Delete or JournalKind.Restore,
				4 => kind is JournalKind.Create or JournalKind.CreateLink,
				_ => true,
			};

		public void Dispose()
		{
			_service.Journal.Changed -= Journal_Changed;
			_refresh?.Cancel();
		}
	}
}
