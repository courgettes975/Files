// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Operations.Tests;

[TestClass]
public sealed class VersionStoreTests
{
	[TestMethod]
	public void SavesListsAndRestores()
	{
		using var folder = new TempFolder();
		var store = new VersionStore(Path.Combine(folder.Path, "store"));
		var file = folder.File("note.txt", "premier");

		var first = store.Save(file);
		Assert.IsNotNull(first);
		File.WriteAllText(file, "second");
		store.Save(file);
		File.WriteAllText(file, "troisieme");

		var versions = store.GetVersions(file);
		Assert.HasCount(2, versions);
		Assert.AreEqual("second", File.ReadAllText(versions[0].StoredPath));

		store.Restore(versions[1]);
		Assert.AreEqual("premier", File.ReadAllText(file));

		// The text that was replaced is kept too.
		var after = store.GetVersions(file);
		Assert.HasCount(3, after);
		Assert.AreEqual(VersionReason.BeforeRestore, after[0].Reason);
		Assert.AreEqual("troisieme", File.ReadAllText(after[0].StoredPath));

		var all = store.GetAll();
		Assert.HasCount(1, all);
		Assert.AreEqual(Path.GetFullPath(file), all[0].OriginalPath);
	}

	[TestMethod]
	public void RestoresADeletedFile()
	{
		using var folder = new TempFolder();
		var store = new VersionStore(Path.Combine(folder.Path, "store"));
		var file = folder.File("photo.jpg", "image");
		store.Save(file, VersionReason.BeforeDelete);
		File.Delete(file);

		store.Restore(store.GetVersions(file)[0]);
		Assert.AreEqual("image", File.ReadAllText(file));
	}

	[TestMethod]
	public void LimitsCountSizeAndDeletes()
	{
		using var folder = new TempFolder();
		var store = new VersionStore(Path.Combine(folder.Path, "store")) { MaxVersionsPerFile = 2, MaxFileSize = 10, MaxTotalSize = 12 };
		var file = folder.File("a.txt", "12345");
		store.Save(file);
		store.Save(file);
		store.Save(file);
		Assert.HasCount(2, store.GetVersions(file));

		Assert.IsNull(store.Save(folder.File("big.txt", "0123456789AB")));

		var other = folder.File("b.txt", "123456");
		store.Save(other);
		store.Prune();
		var total = store.GetAll().Sum(item => item.TotalSize);
		Assert.IsLessThanOrEqualTo(12L, total);
		Assert.HasCount(1, store.GetVersions(other));

		store.Delete(store.GetVersions(other)[0]);
		Assert.HasCount(0, store.GetVersions(other));
	}
}
