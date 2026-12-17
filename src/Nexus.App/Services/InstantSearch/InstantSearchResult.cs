// Copyright (c) NEXUS
// Licensed under the MIT License.

using Nexus.Search.Index;

namespace Files.App.Services.InstantSearch
{
	/// <summary>
	/// A line of the instant search results.
	/// </summary>
	public sealed class InstantSearchResult(IndexedItem item, string? excerpt = null)
	{
		public IndexedItem Item { get; } = item;

		public string Name
			=> Item.Name;

		public string Folder
			=> Item.Folder;

		public string Glyph
			=> Item.IsDirectory ? "\uE8B7" : "\uE8A5";

		public string Excerpt { get; } = excerpt ?? string.Empty;

		public bool HasExcerpt
			=> Excerpt.Length > 0;

		public string Details
			=> Item.IsDirectory
				? Item.ModifiedUtc.ToLocalTime().ToString("g")
				: $"{Item.Size.ToSizeString()}  {Item.ModifiedUtc.ToLocalTime():g}";
	}
}
