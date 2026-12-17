// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using Nexus.Search.Notes;
using System.IO;
using Windows.Win32;

namespace Files.App.Services.Notes
{
	/// <summary>
	/// Notes on files and folders: stored with the item (NTFS stream, follows renames and moves on the same drive)
	/// and in an index, to list and search them.
	/// </summary>
	public sealed class FileNotesService
	{
		private const string StreamName = ":nexus.note";

		public FileNotesService()
		{
			Index = new NoteIndex(Path.Combine(AppStorage.LocalFolderPath, "Notes", "notes.json"));
		}

		public NoteIndex Index { get; }

		/// <summary>Note of an item: from the index, or read from the item when it was moved.</summary>
		public string Get(string path)
		{
			var text = Index.Get(path);
			if (text.Length > 0)
				return text;

			text = Win32Helper.ReadStringFromFile(path + StreamName) ?? string.Empty;
			if (text.Length > 0)
				Index.Set(path, text);

			return text;
		}

		/// <summary>Saves the note; an empty text removes it. The item keeps its date and read-only attribute.</summary>
		public Task SetAsync(string path, string text)
			=> Task.Run(() =>
			{
				Index.Set(path, text);

				var isReadOnly = false;
				try
				{
					var hasDate = Win32Helper.GetFileDateModified(path, out var modified);
					isReadOnly = Win32Helper.HasFileAttribute(path, FileAttributes.ReadOnly);
					if (isReadOnly)
						Win32Helper.UnsetFileAttribute(path, FileAttributes.ReadOnly);

					var stored = string.IsNullOrWhiteSpace(text)
						? PInvoke.DeleteFileFromApp(path + StreamName) || !File.Exists(path + StreamName)
						: Win32Helper.WriteStringToFile(path + StreamName, text.Trim());

					// Drives without NTFS streams (FAT, some cloud folders) keep the note in the index only.
					if (!stored)
						App.Logger.LogInformation("Note kept in the index only for '{Path}'", LogPathHelper.RedactPath(path));

					if (hasDate)
						Win32Helper.SetFileDateModified(path, modified);
				}
				catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
				{
					App.Logger.LogInformation(ex, "Note kept in the index only for '{Path}'", LogPathHelper.RedactPath(path));
				}
				finally
				{
					if (isReadOnly)
						SafetyExtensions.IgnoreExceptions(() => Win32Helper.SetFileAttribute(path, FileAttributes.ReadOnly), App.Logger);
				}
			});

		/// <summary>Forgets the notes of items that no longer exist.</summary>
		public Task PruneAsync()
			=> Task.Run(() => Index.Prune(Path.Exists));
	}
}
