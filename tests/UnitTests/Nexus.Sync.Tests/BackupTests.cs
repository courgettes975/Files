// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nexus.Sync.Versioning;

namespace Nexus.Sync.Tests;

[TestClass]
public sealed class BackupTests
{
	private static readonly DateTime Start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

	private string _root = string.Empty;
	private string _source = string.Empty;
	private string _backup = string.Empty;

	[TestInitialize]
	public void Setup()
	{
		_root = Path.Combine(Path.GetTempPath(), "nexus-backup-" + Guid.NewGuid().ToString("N"));
		_source = Path.Combine(_root, "source");
		_backup = Path.Combine(_root, "backup");
		Directory.CreateDirectory(_source);
	}

	[TestCleanup]
	public void Cleanup()
		=> Directory.Delete(_root, true);

	private void Write(string relative, string content, int minutes)
	{
		var path = Path.Combine(_source, relative);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, content);
		File.SetLastWriteTimeUtc(path, Start.AddMinutes(minutes));
	}

	/// <summary>Version ids come from the clock: wait so each run gets its own.</summary>
	private async Task<BackupResult> RunAsync(int keep = 30)
	{
		var result = await VersionedBackup.RunAsync(_source, _backup, keep);
		await Task.Delay(1100);
		return result;
	}

	[TestMethod]
	public async Task StoresOnlyChangesAndRestoresEachVersion()
	{
		Write("a.txt", "a1", 0);
		Write("sub/b.txt", "b1", 0);
		var first = await RunAsync();
		Assert.AreEqual(2, first.Changed);

		Write("a.txt", "a2", 5);
		File.Delete(Path.Combine(_source, "sub/b.txt"));
		var second = await RunAsync();
		Assert.AreEqual(1, second.Changed);
		Assert.AreEqual(0, second.Unchanged);

		// Nothing changed: no new version.
		var third = await RunAsync();
		Assert.IsNull(third.VersionId);
		Assert.AreEqual(2, VersionedBackup.GetVersions(_backup).Count);

		var restoreFirst = Path.Combine(_root, "r1");
		Assert.AreEqual(2, await VersionedBackup.RestoreAsync(_backup, first.VersionId!, restoreFirst));
		Assert.AreEqual("a1", File.ReadAllText(Path.Combine(restoreFirst, "a.txt")));
		Assert.AreEqual("b1", File.ReadAllText(Path.Combine(restoreFirst, "sub/b.txt")));
		Assert.AreEqual(Start, File.GetLastWriteTimeUtc(Path.Combine(restoreFirst, "a.txt")));

		var restoreSecond = Path.Combine(_root, "r2");
		await VersionedBackup.RestoreAsync(_backup, second.VersionId!, restoreSecond);
		Assert.AreEqual("a2", File.ReadAllText(Path.Combine(restoreSecond, "a.txt")));
		Assert.IsFalse(File.Exists(Path.Combine(restoreSecond, "sub/b.txt")));

		var versions = VersionedBackup.GetFileVersions(_backup, "a.txt");
		Assert.AreEqual(2, versions.Count);
		Assert.AreEqual("a1", File.ReadAllText(VersionedBackup.GetStoredPath(_backup, versions[0], "a.txt")));
	}

	[TestMethod]
	public async Task PruningKeepsEveryRemainingVersionRestorable()
	{
		Write("keep.txt", "k", 0);
		Write("gone-and-back.txt", "g", 0);
		await RunAsync();

		File.Delete(Path.Combine(_source, "gone-and-back.txt"));
		Write("x.txt", "x1", 1);
		await RunAsync();

		Write("x.txt", "x2", 2);
		await RunAsync();

		Write("x.txt", "x3", 3);
		var last = await RunAsync(keep: 2);
		Assert.AreEqual(2, last.Pruned);

		var versions = VersionedBackup.GetVersions(_backup);
		Assert.AreEqual(2, versions.Count);
		foreach (var version in versions)
		{
			var target = Path.Combine(_root, "restore-" + version.Id);
			await VersionedBackup.RestoreAsync(_backup, version.Id, target);
			Assert.AreEqual("k", File.ReadAllText(Path.Combine(target, "keep.txt")));
		}
	}

	[TestMethod]
	public async Task RestoresOneFolderOnly()
	{
		Write("a/1.txt", "1", 0);
		Write("b/2.txt", "2", 0);
		var result = await RunAsync();

		var target = Path.Combine(_root, "only-a");
		Assert.AreEqual(1, await VersionedBackup.RestoreAsync(_backup, result.VersionId!, target, "a"));
		Assert.IsFalse(Directory.Exists(Path.Combine(target, "b")));
	}

	[TestMethod]
	public async Task RefusesADestinationInsideTheSource()
	{
		Write("a.txt", "a", 0);
		await Assert.ThrowsExactlyAsync<IOException>(() => VersionedBackup.RunAsync(_source, Path.Combine(_source, "backup"), 5));
	}
}
