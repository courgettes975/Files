// Copyright (c) NEXUS
// Licensed under the MIT License.

using Nexus.Operations.History;
using System.IO;

namespace Files.App.ViewModels.History
{
	/// <summary>A line of the operations list.</summary>
	public sealed class HistoryEntryItem(JournalEntry entry, UndoAvailability availability)
	{
		public JournalEntry Entry { get; } = entry;

		public UndoAvailability Availability { get; } = availability;

		public bool CanUndo
			=> Availability == UndoAvailability.Available;

		public string TimeText
			=> Entry.TimeUtc.ToLocalTime().ToString("g");

		public string KindText
			=> Entry.Kind switch
			{
				JournalKind.Create => Strings.HistoryKindCreate.GetLocalizedResource(),
				JournalKind.CreateLink => Strings.HistoryKindCreateLink.GetLocalizedResource(),
				JournalKind.Rename => Strings.HistoryKindRename.GetLocalizedResource(),
				JournalKind.Copy => Strings.HistoryKindCopy.GetLocalizedResource(),
				JournalKind.Move => Strings.HistoryKindMove.GetLocalizedResource(),
				JournalKind.Extract => Strings.HistoryKindExtract.GetLocalizedResource(),
				JournalKind.Recycle => Strings.HistoryKindRecycle.GetLocalizedResource(),
				JournalKind.Restore => Strings.HistoryKindRestore.GetLocalizedResource(),
				_ => Strings.HistoryKindDelete.GetLocalizedResource(),
			};

		public string Glyph
			=> Entry.Kind switch
			{
				JournalKind.Create or JournalKind.CreateLink => "\uE710",
				JournalKind.Rename => "\uE8AC",
				JournalKind.Copy => "\uE8C8",
				JournalKind.Move => "\uE8DE",
				JournalKind.Extract => "\uE8B7",
				JournalKind.Restore => "\uE777",
				_ => "\uE74D",
			};

		/// <summary>Names of the items, for example "photo.jpg and 3 others".</summary>
		public string Summary
		{
			get
			{
				var items = Entry.Kind == JournalKind.Rename && Entry.Destinations.Count > 0 ? Entry.Destinations : Entry.Sources.Count > 0 ? Entry.Sources : Entry.Destinations;
				if (items.Count == 0)
					return string.Empty;

				var first = Path.GetFileName(items[0].Path.TrimEnd('\\'));
				if (Entry.Kind == JournalKind.Rename && Entry.Sources.Count > 0)
					first = $"{Path.GetFileName(Entry.Sources[0].Path.TrimEnd('\\'))} > {first}";

				return items.Count == 1 ? first : string.Format(Strings.HistoryAndOthers.GetLocalizedResource(), first, items.Count - 1);
			}
		}

		/// <summary>Folders involved, for example "C:\Docs > D:\Backup".</summary>
		public string FolderText
		{
			get
			{
				var from = Entry.Sources.Count > 0 ? Path.GetDirectoryName(Entry.Sources[0].Path) : null;
				var to = Entry.Destinations.Count > 0 ? Path.GetDirectoryName(Entry.Destinations[0].Path) : null;
				if (Entry.Kind is JournalKind.Recycle)
					return from ?? string.Empty;
				if (Entry.Kind is JournalKind.Restore)
					return to ?? string.Empty;

				return to is null || string.Equals(from, to, StringComparison.OrdinalIgnoreCase) ? from ?? to ?? string.Empty : $"{from} > {to}";
			}
		}

		/// <summary>The folder to open for this operation.</summary>
		public string? Location
			=> Entry.Kind switch
			{
				JournalKind.Recycle or JournalKind.Delete => Entry.Sources.Select(item => Path.GetDirectoryName(item.Path)).FirstOrDefault(),
				_ => Entry.Destinations.Concat(Entry.Sources).Select(item => Path.GetDirectoryName(item.Path)).FirstOrDefault(),
			};

		public string StatusText
			=> Availability switch
			{
				UndoAvailability.AlreadyUndone => Strings.HistoryStatusUndone.GetLocalizedResource(),
				UndoAvailability.NotUndoable => Entry.Kind == JournalKind.Delete ? Strings.HistoryStatusPermanent.GetLocalizedResource() : Strings.HistoryStatusNoUndo.GetLocalizedResource(),
				UndoAvailability.ItemsMissing => Strings.HistoryStatusMissing.GetLocalizedResource(),
				UndoAvailability.PathTaken => Strings.HistoryStatusTaken.GetLocalizedResource(),
				_ => string.Empty,
			};

		public bool HasStatus
			=> Availability != UndoAvailability.Available;
	}

	/// <summary>A file that has kept versions.</summary>
	public sealed class VersionedFileItem(VersionedFile file)
	{
		public VersionedFile File { get; } = file;

		public string Name
			=> Path.GetFileName(File.OriginalPath);

		public string Folder
			=> Path.GetDirectoryName(File.OriginalPath) ?? string.Empty;

		public string Details
			=> string.Format(Strings.HistoryVersionCount.GetLocalizedResource(), File.Versions.Count, File.LastSavedUtc.ToLocalTime().ToString("g"));

		public bool IsDeleted
			=> !System.IO.File.Exists(File.OriginalPath);
	}

	/// <summary>One kept version of a file.</summary>
	public sealed class FileVersionItem(FileVersion version)
	{
		public FileVersion Version { get; } = version;

		public string TimeText
			=> Version.SavedUtc.ToLocalTime().ToString("g");

		public string Details
			=> string.Format(Strings.HistoryVersionDetails.GetLocalizedResource(), Version.Size.ToSizeString(), Version.Reason switch
			{
				VersionReason.BeforeDelete => Strings.HistoryReasonDelete.GetLocalizedResource(),
				VersionReason.BeforeRestore => Strings.HistoryReasonRestore.GetLocalizedResource(),
				_ => Strings.HistoryReasonManual.GetLocalizedResource(),
			});
	}
}
