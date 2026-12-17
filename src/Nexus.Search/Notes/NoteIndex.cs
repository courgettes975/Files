// Copyright (c) NEXUS
// Licensed under the MIT License.

using Nexus.Search.Index;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nexus.Search.Notes;

/// <summary>A note written on a file or folder.</summary>
public sealed record FileNote(string Path, string Text, DateTime UpdatedUtc);

/// <summary>An item shown in the tags and notes list.</summary>
public sealed record OrganizedItem(string Path, IReadOnlyList<string> TagIds, string Note);

/// <summary>
/// Keeps every note in one JSON file, so notes can be listed and searched without opening the files.
/// The note itself also lives with the file (see the app), this index can be rebuilt from it.
/// </summary>
public sealed class NoteIndex
{
	private readonly Lock _lock = new();
	private readonly string _path;
	private Dictionary<string, FileNote> _notes;

	public NoteIndex(string path)
	{
		_path = path;
		_notes = Load(path).ToDictionary(n => n.Path, StringComparer.OrdinalIgnoreCase);
	}

	public event EventHandler? Changed;

	public IReadOnlyList<FileNote> Notes
	{
		get
		{
			lock (_lock)
				return _notes.Values.OrderBy(n => n.Path, StringComparer.OrdinalIgnoreCase).ToList();
		}
	}

	public string Get(string path)
	{
		lock (_lock)
			return _notes.TryGetValue(path, out var note) ? note.Text : string.Empty;
	}

	/// <summary>Saves the note of a path; an empty text removes it.</summary>
	public void Set(string path, string text)
	{
		lock (_lock)
		{
			if (string.IsNullOrWhiteSpace(text))
				_notes.Remove(path);
			else
				_notes[path] = new(path, text.Trim(), DateTime.UtcNow);
			Save();
		}

		Changed?.Invoke(this, EventArgs.Empty);
	}

	/// <summary>Follows a renamed or moved item, and the items inside a folder.</summary>
	public void Move(string oldPath, string newPath)
	{
		lock (_lock)
		{
			var prefix = oldPath.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
			var moved = _notes.Values.Where(n => string.Equals(n.Path, oldPath, StringComparison.OrdinalIgnoreCase) || n.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
			if (moved.Count == 0)
				return;

			foreach (var note in moved)
			{
				_notes.Remove(note.Path);
				var path = newPath + note.Path[oldPath.Length..];
				_notes[path] = note with { Path = path };
			}

			Save();
		}

		Changed?.Invoke(this, EventArgs.Empty);
	}

	/// <summary>Removes the notes of items that no longer exist.</summary>
	public int Prune(Func<string, bool> exists)
	{
		int removed;
		lock (_lock)
		{
			var missing = _notes.Keys.Where(path => !exists(path)).ToList();
			foreach (var path in missing)
				_notes.Remove(path);
			removed = missing.Count;
			if (removed > 0)
				Save();
		}

		if (removed > 0)
			Changed?.Invoke(this, EventArgs.Empty);
		return removed;
	}

	private void Save()
	{
		Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
		var temporary = _path + ".tmp";
		File.WriteAllText(temporary, JsonSerializer.Serialize(_notes.Values.ToList(), NoteJsonContext.Default.ListFileNote));
		File.Move(temporary, _path, true);
	}

	private static List<FileNote> Load(string path)
	{
		try
		{
			return File.Exists(path) ? JsonSerializer.Deserialize(File.ReadAllText(path), NoteJsonContext.Default.ListFileNote) ?? [] : [];
		}
		catch (JsonException)
		{
			return [];
		}
	}

	/// <summary>
	/// Merges tagged items and noted items, then keeps those that have all <paramref name="tagIds"/>,
	/// contain <paramref name="text"/> in their name or note (case and accents ignored) and are under <paramref name="folder"/>.
	/// </summary>
	public static IReadOnlyList<OrganizedItem> Filter(
		IEnumerable<(string Path, IReadOnlyList<string> TagIds)> tagged,
		IEnumerable<FileNote> notes,
		IReadOnlyCollection<string> tagIds,
		string text,
		string? folder)
	{
		var items = new Dictionary<string, OrganizedItem>(StringComparer.OrdinalIgnoreCase);
		foreach (var (path, tags) in tagged)
			items[path] = new(path, tags, string.Empty);
		foreach (var note in notes)
			items[note.Path] = items.TryGetValue(note.Path, out var item) ? item with { Note = note.Text } : new(note.Path, [], note.Text);

		var folded = SearchText.Fold(text.Trim());
		var prefix = folder is { Length: > 0 } ? folder.TrimEnd('\\', '/') + Path.DirectorySeparatorChar : null;
		return items.Values
			.Where(item => tagIds.All(id => item.TagIds.Contains(id)))
			.Where(item => folded.Length == 0
				|| SearchText.Fold(Path.GetFileName(item.Path)).Contains(folded, StringComparison.Ordinal)
				|| SearchText.Fold(item.Note).Contains(folded, StringComparison.Ordinal))
			.Where(item => prefix is null || item.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
			.OrderBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
			.ToList();
	}
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(List<FileNote>))]
internal sealed partial class NoteJsonContext : JsonSerializerContext
{
}
