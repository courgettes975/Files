// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Search.Tests;

internal sealed class TempFolder : IDisposable
{
	public TempFolder()
	{
		Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nexus-search-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path);
	}

	public string Path { get; }

	public string File(string relativePath, string content = "")
	{
		var full = System.IO.Path.Combine(Path, relativePath);
		Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
		System.IO.File.WriteAllText(full, content);
		return full;
	}

	public void Dispose()
		=> Directory.Delete(Path, recursive: true);
}
