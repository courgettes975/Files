// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Search.Index;

/// <summary>
/// A query typed in the instant search: words that must all appear in the name, plus optional filters.
/// </summary>
/// <remarks>
/// Filters: "ext:pdf" or "*.pdf" (extension, several allowed), "type:folder" or "type:file".
/// A word with "\" is matched against the folder path too.
/// </remarks>
public sealed class SearchQuery
{
	private SearchQuery(List<string> words, List<string> pathWords, HashSet<string> extensions, bool? folders)
	{
		Words = words;
		PathWords = pathWords;
		Extensions = extensions;
		FoldersOnly = folders;
	}

	public IReadOnlyList<string> Words { get; }

	/// <summary>The words as one phrase, for the search in file content.</summary>
	public string Phrase
		=> string.Join(' ', Words);

	public IReadOnlyList<string> PathWords { get; }

	/// <summary>Extensions with their dot, folded.</summary>
	public IReadOnlySet<string> Extensions { get; }

	/// <summary>True for folders only, false for files only, null for both.</summary>
	public bool? FoldersOnly { get; }

	public bool IsEmpty
		=> Words.Count == 0 && PathWords.Count == 0 && Extensions.Count == 0 && FoldersOnly is null;

	public static SearchQuery Parse(string? text)
	{
		var words = new List<string>();
		var pathWords = new List<string>();
		var extensions = new HashSet<string>(StringComparer.Ordinal);
		bool? folders = null;

		foreach (var raw in SearchText.Fold(text ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			if (raw.StartsWith("ext:", StringComparison.Ordinal) && raw.Length > 4)
			{
				foreach (var extension in raw[4..].Split(',', StringSplitOptions.RemoveEmptyEntries))
					extensions.Add("." + extension.TrimStart('.'));
			}
			else if (raw.StartsWith("*.", StringComparison.Ordinal) && raw.Length > 2 && raw.IndexOfAny(['*', '?'], 2) < 0)
			{
				extensions.Add(raw[1..]);
			}
			else if (raw is "type:folder" or "type:dossier")
			{
				folders = true;
			}
			else if (raw is "type:file" or "type:fichier")
			{
				folders = false;
			}
			else if (raw.Contains('\\') || raw.Contains('/'))
			{
				pathWords.Add(raw.Replace('/', '\\').Trim('\\'));
			}
			else
			{
				words.Add(raw.Trim('*'));
			}
		}

		words.RemoveAll(string.IsNullOrEmpty);
		pathWords.RemoveAll(string.IsNullOrEmpty);
		return new SearchQuery(words, pathWords, extensions, folders);
	}
}
