// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Automation.Tests;

internal sealed class TempFolder : IDisposable
{
	public TempFolder()
	{
		Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nexus-auto-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path);
	}

	public string Path { get; }

	public string File(string relative, string content = "x", DateTime? modified = null)
	{
		var full = System.IO.Path.Combine(Path, relative);
		Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
		System.IO.File.WriteAllText(full, content);
		if (modified is { } date)
			System.IO.File.SetLastWriteTime(full, date);
		return full;
	}

	public bool Exists(string relative)
		=> System.IO.File.Exists(System.IO.Path.Combine(Path, relative));

	public void Dispose()
		=> Directory.Delete(Path, recursive: true);
}
