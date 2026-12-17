// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Operations.History
{
	/// <summary>
	/// Tells whether a journal entry can still be undone, by looking at the disk as it is now.
	/// </summary>
	public static class JournalUndo
	{
		public static UndoAvailability Check(JournalEntry entry)
			=> Check(entry, Exists);

		/// <param name="exists">Tells whether a file or folder exists at a path.</param>
		public static UndoAvailability Check(JournalEntry entry, Func<string, bool> exists)
		{
			if (entry.IsUndone)
				return UndoAvailability.AlreadyUndone;

			switch (entry.Kind)
			{
				case JournalKind.Delete:
				case JournalKind.Extract:
					return UndoAvailability.NotUndoable;

				case JournalKind.Create:
				case JournalKind.CreateLink:
				case JournalKind.Copy:
				case JournalKind.Restore:
					// Undo removes (or recycles again) what the operation made.
					return entry.CreatedItems.Count > 0 && entry.CreatedItems.Any(item => exists(item.Path))
						? UndoAvailability.Available
						: UndoAvailability.ItemsMissing;

				case JournalKind.Rename:
				case JournalKind.Move:
				case JournalKind.Recycle:
					// Undo puts the items back where they were.
					if (entry.Destinations.Count == 0 || !entry.Destinations.Any(item => exists(item.Path)))
						return UndoAvailability.ItemsMissing;

					// A rename that only changes the case keeps the same path on Windows.
					return entry.Sources
						.Where((item, index) => index >= entry.Destinations.Count || !string.Equals(item.Path, entry.Destinations[index].Path, StringComparison.OrdinalIgnoreCase))
						.Any(item => exists(item.Path))
						? UndoAvailability.PathTaken
						: UndoAvailability.Available;

				default:
					return UndoAvailability.NotUndoable;
			}
		}

		/// <summary>Tells whether the entry mentions the text, in a name or a path, ignoring case and accents.</summary>
		public static bool Matches(JournalEntry entry, string text)
		{
			var words = Fold(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
			if (words.Length == 0)
				return true;

			var haystack = Fold(string.Join('\n', entry.Sources.Concat(entry.Destinations).Select(item => item.Path)));
			return words.All(haystack.Contains);
		}

		private static bool Exists(string path)
			=> File.Exists(path) || Directory.Exists(path);

		private static string Fold(string text)
		{
			var decomposed = text.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
			var builder = new System.Text.StringBuilder(decomposed.Length);
			foreach (var c in decomposed)
			{
				if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
					builder.Append(c);
			}

			return builder.ToString();
		}
	}
}
