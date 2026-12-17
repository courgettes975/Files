// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Search.Index;

/// <summary>
/// A file or folder found by the instant search.
/// </summary>
public sealed record IndexedItem(string Path, string Name, bool IsDirectory, long Size, DateTime ModifiedUtc)
{
	public string Folder
		=> System.IO.Path.GetDirectoryName(Path) ?? string.Empty;
}
