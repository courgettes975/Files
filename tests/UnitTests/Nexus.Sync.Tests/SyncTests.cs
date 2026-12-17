// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nexus.Sync.Sync;

namespace Nexus.Sync.Tests;

[TestClass]
public sealed class SyncTests
{
	private static readonly DateTime Old = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
	private static readonly DateTime Recent = Old.AddHours(1);

	private string _root = string.Empty;
	private string _left = string.Empty;
	private string _right = string.Empty;

	[TestInitialize]
	public void Setup()
	{
		_root = Path.Combine(Path.GetTempPath(), "nexus-sync-" + Guid.NewGuid().ToString("N"));
		_left = Path.Combine(_root, "left");
		_right = Path.Combine(_root, "right");
		Directory.CreateDirectory(_left);
		Directory.CreateDirectory(_right);
	}

	[TestCleanup]
	public void Cleanup()
		=> Directory.Delete(_root, true);

	private void Write(string side, string relative, string content, DateTime date)
	{
		var path = Path.Combine(side, relative);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, content);
		File.SetLastWriteTimeUtc(path, date);
	}

	private static string Read(string side, string relative)
		=> File.ReadAllText(Path.Combine(side, relative));

	[TestMethod]
	public async Task MirrorMakesRightIdenticalAndKeepsDeletedItemsInTrash()
	{
		Write(_left, "new/a.txt", "a", Old);
		Write(_left, "changed.txt", "left", Recent);
		Write(_right, "changed.txt", "right", Old);
		Write(_right, "older-left.txt", "right", Recent);
		Write(_left, "older-left.txt", "left", Old);
		Write(_right, "extra/b.txt", "b", Old);
		Write(_right, "extra.txt", "x", Old);

		var result = await FolderSync.SyncAsync(_left, _right, SyncMode.Mirror);

		Assert.IsTrue(result.Succeeded);
		Assert.AreEqual("a", Read(_right, "new/a.txt"));
		Assert.AreEqual("left", Read(_right, "changed.txt"));
		Assert.AreEqual("left", Read(_right, "older-left.txt"));
		Assert.IsFalse(Directory.Exists(Path.Combine(_right, "extra")));
		Assert.IsFalse(File.Exists(Path.Combine(_right, "extra.txt")));
		Assert.AreEqual(2, result.Deleted);

		var trash = Directory.GetDirectories(Path.Combine(_right, FolderSync.TrashFolderName)).Single();
		Assert.AreEqual("b", File.ReadAllText(Path.Combine(trash, "extra", "b.txt")));
		Assert.AreEqual(Old, File.GetLastWriteTimeUtc(Path.Combine(_right, "new/a.txt")));

		// A second run has nothing to do: the trash folder is ignored.
		Assert.AreEqual(0, (await FolderSync.PlanAsync(_left, _right, SyncMode.Mirror)).Count);
	}

	[TestMethod]
	public async Task UpdateNeverDeletesAndReportsConflicts()
	{
		Write(_left, "a.txt", "left", Recent);
		Write(_right, "a.txt", "right", Old);
		Write(_left, "b.txt", "left", Old);
		Write(_right, "b.txt", "right", Recent);
		Write(_right, "only-right.txt", "r", Old);

		var result = await FolderSync.SyncAsync(_left, _right, SyncMode.Update);

		Assert.AreEqual(1, result.Copied);
		Assert.AreEqual(0, result.Deleted);
		CollectionAssert.AreEqual(new[] { "b.txt" }, result.Conflicts.ToArray());
		Assert.AreEqual("left", Read(_right, "a.txt"));
		Assert.AreEqual("right", Read(_right, "b.txt"));
		Assert.IsTrue(File.Exists(Path.Combine(_right, "only-right.txt")));
	}

	[TestMethod]
	public async Task TwoWayCopiesTheNewestBothWays()
	{
		Write(_left, "l.txt", "l", Old);
		Write(_right, "r/r.txt", "r", Old);
		Write(_left, "both.txt", "old", Old);
		Write(_right, "both.txt", "new", Recent);

		var result = await FolderSync.SyncAsync(_left, _right, SyncMode.TwoWay);

		Assert.IsTrue(result.Succeeded);
		Assert.AreEqual("l", Read(_right, "l.txt"));
		Assert.AreEqual("r", Read(_left, "r/r.txt"));
		Assert.AreEqual("new", Read(_left, "both.txt"));
		Assert.AreEqual(0, (await FolderSync.PlanAsync(_left, _right, SyncMode.TwoWay)).Count);
	}

	[TestMethod]
	public async Task MirrorReplacesAFileByAFolder()
	{
		Write(_left, "item/inside.txt", "i", Old);
		Write(_right, "item", "file", Old);

		var result = await FolderSync.SyncAsync(_left, _right, SyncMode.Mirror);

		Assert.IsTrue(result.Succeeded, string.Join("; ", result.Failures));
		Assert.AreEqual("i", Read(_right, "item/inside.txt"));
	}

	[TestMethod]
	public void StoreSavesAndReloadsJobs()
	{
		var path = Path.Combine(_root, "jobs.json");
		var store = new SyncJobStore(path);
		var job = new SyncJob { Name = "Photos", Left = _left, Right = _right, Mode = SyncMode.Mirror, IntervalMinutes = 60 };
		store.Save(job);
		store.Save(job with { Name = "Photos 2" });

		var reloaded = new SyncJobStore(path).Jobs.Single();
		Assert.AreEqual("Photos 2", reloaded.Name);
		Assert.AreEqual(SyncMode.Mirror, reloaded.Mode);
		Assert.IsTrue(reloaded.IsDue(DateTime.UtcNow));
		Assert.IsFalse((reloaded with { LastRunUtc = DateTime.UtcNow }).IsDue(DateTime.UtcNow));
		Assert.IsFalse((reloaded with { IntervalMinutes = 0 }).IsDue(DateTime.UtcNow));
	}
}
