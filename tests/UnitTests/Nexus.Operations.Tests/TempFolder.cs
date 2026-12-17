// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Operations.Tests;

internal sealed class TempFolder : IDisposable
{
	public TempFolder()
	{
		Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nexus-rename-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path);
	}

	public string Path { get; }

	public string File(string name, string content = "", DateTime? modified = null)
	{
		var full = System.IO.Path.Combine(Path, name);
		System.IO.File.WriteAllText(full, content);
		if (modified is { } date)
			System.IO.File.SetLastWriteTime(full, date);
		return full;
	}

	public string[] Names()
		=> Directory.EnumerateFileSystemEntries(Path).Select(System.IO.Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal).ToArray();

	public void Dispose()
		=> Directory.Delete(Path, recursive: true);
}
