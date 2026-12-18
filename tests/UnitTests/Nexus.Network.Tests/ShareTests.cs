// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Security.Cryptography;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nexus.Network.Protocol;
using Nexus.Network.Security;
using Nexus.Network.Shares;
using Nexus.Network.Transfer;

namespace Nexus.Network.Tests;

[TestClass]
public sealed class ShareTests
{
	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

	private string _root = string.Empty;

	[TestInitialize]
	public void Initialize()
		=> _root = Directory.CreateTempSubdirectory("nexus-share").FullName;

	[TestCleanup]
	public void Cleanup()
		=> Directory.Delete(_root, true);

	private static LanNode CreateNode(string name, IShareProvider? shares = null)
	{
		var node = new LanNode(new LocalIdentity(Guid.NewGuid(), name, name + "-PC"), PlainConnectionSecurity.Instance, new InMemoryTrustStore(), port: 0)
		{
			ShareProvider = shares,
		};
		node.Start();
		return node;
	}

	private sealed class FixedShares(params SharedFolder[] shares) : IShareProvider
	{
		public IReadOnlyList<SharedFolder> GetShares(Guid peerId)
			=> shares;
	}

	private string CreateSharedFolder()
	{
		var folder = Directory.CreateDirectory(Path.Combine(_root, "Projets")).FullName;
		Directory.CreateDirectory(Path.Combine(folder, "Plans", "Niveaux"));
		File.WriteAllBytes(Path.Combine(folder, "Plans", "Niveaux", "rdc.bin"), RandomNumberGenerator.GetBytes(300_000));
		File.WriteAllText(Path.Combine(folder, "notes.txt"), "notes");
		File.WriteAllText(Path.Combine(folder, "en-cours.txt" + ShareAccess.PartialExtension), "partiel");
		return folder;
	}

	[TestMethod]
	[DataRow(long.MinValue)]
	[DataRow(long.MaxValue)]
	public void HostileTimesAreClampedToFileTimes(long milliseconds)
	{
		var time = ShareAccess.FromUnix(milliseconds);
		Assert.IsTrue(time >= DateTime.FromFileTimeUtc(0) && time.Year <= 9999);
	}

	[TestMethod]
	public async Task ListsAndBrowsesSharedFolder()
	{
		var shared = new SharedFolder(Guid.NewGuid(), "Projets", CreateSharedFolder(), []);
		await using var owner = CreateNode("Alice", new FixedShares(shared));
		await using var reader = CreateNode("Bob");
		var peer = LanNodeTests.PeerOf(owner);

		var shares = await reader.ListSharesAsync(peer).WaitAsync(Timeout);
		Assert.AreEqual(1, shares.Count);
		Assert.AreEqual("Projets", shares[0].Name);

		var top = await reader.BrowseShareAsync(peer, shared.Id, string.Empty, false).WaitAsync(Timeout);
		CollectionAssert.AreEquivalent(new[] { "Plans", "notes.txt" }, top.Select(e => e.RelativePath).ToArray());
		Assert.IsTrue(top.Single(e => e.RelativePath == "Plans").IsFolder);

		var all = await reader.BrowseShareAsync(peer, shared.Id, string.Empty, true).WaitAsync(Timeout);
		CollectionAssert.AreEquivalent(new[] { "Plans/Niveaux/rdc.bin", "notes.txt" }, all.Select(e => e.RelativePath).ToArray());
		Assert.AreEqual(300_000, all.Single(e => e.RelativePath.EndsWith("rdc.bin")).Length);

		var inner = await reader.BrowseShareAsync(peer, shared.Id, "Plans", false).WaitAsync(Timeout);
		Assert.AreEqual("Niveaux", inner.Single().RelativePath);
	}

	[TestMethod]
	public async Task RefusesPathsOutsideShareAndUnknownShares()
	{
		var shared = new SharedFolder(Guid.NewGuid(), "Projets", CreateSharedFolder(), []);
		File.WriteAllText(Path.Combine(_root, "secret.txt"), "secret");
		await using var owner = CreateNode("Alice", new FixedShares(shared));
		await using var reader = CreateNode("Bob");
		var peer = LanNodeTests.PeerOf(owner);
		var target = Path.Combine(_root, "copie.txt");

		await Assert.ThrowsExactlyAsync<ArgumentException>(() => reader.DownloadShareFileAsync(peer, shared.Id, "../secret.txt", target));
		await Assert.ThrowsExactlyAsync<ShareRequestException>(() => reader.BrowseShareAsync(peer, Guid.NewGuid(), string.Empty, false));
		await Assert.ThrowsExactlyAsync<ShareRequestException>(() => reader.DownloadShareFileAsync(peer, shared.Id, "absent.txt", target));
		Assert.IsFalse(File.Exists(target));
	}

	[TestMethod]
	public async Task SharesHiddenFromPeersNotAllowed()
	{
		var shared = new SharedFolder(Guid.NewGuid(), "Projets", CreateSharedFolder(), [Guid.NewGuid()]);
		var store = new ShareStore(Path.Combine(_root, "shares.json"));
		store.Save(shared);
		await using var owner = CreateNode("Alice", store);
		await using var reader = CreateNode("Bob");

		var shares = await reader.ListSharesAsync(LanNodeTests.PeerOf(owner)).WaitAsync(Timeout);
		Assert.AreEqual(0, shares.Count);
	}

	[TestMethod]
	public async Task DownloadKeepsContentAndWriteTime()
	{
		var folder = CreateSharedFolder();
		var source = Path.Combine(folder, "Plans", "Niveaux", "rdc.bin");
		var time = new DateTime(2025, 3, 4, 10, 20, 30, DateTimeKind.Utc);
		File.SetLastWriteTimeUtc(source, time);
		var shared = new SharedFolder(Guid.NewGuid(), "Projets", folder, []);
		await using var owner = CreateNode("Alice", new FixedShares(shared));
		await using var reader = CreateNode("Bob");
		var target = Path.Combine(_root, "copie", "rdc.bin");

		await reader.DownloadShareFileAsync(LanNodeTests.PeerOf(owner), shared.Id, "Plans/Niveaux/rdc.bin", target).WaitAsync(Timeout);

		CollectionAssert.AreEqual(File.ReadAllBytes(source), File.ReadAllBytes(target));
		Assert.AreEqual(time, File.GetLastWriteTimeUtc(target));
		Assert.IsFalse(File.Exists(target + ShareAccess.PartialExtension));
	}

	[TestMethod]
	public async Task SyncCopiesNewAndChangedFilesAndKeepsLocalChanges()
	{
		var folder = CreateSharedFolder();
		var shared = new SharedFolder(Guid.NewGuid(), "Projets", folder, []);
		await using var owner = CreateNode("Alice", new FixedShares(shared));
		await using var reader = CreateNode("Bob");
		var peer = LanNodeTests.PeerOf(owner);
		var local = Path.Combine(_root, "Copie");
		var subscription = new ShareSubscription(Guid.NewGuid(), owner.Identity.Id, "Alice", shared.Id, "Projets", local);

		var first = await ShareSync.RunAsync(reader, peer, subscription).WaitAsync(Timeout);
		Assert.AreEqual(2, first.Downloaded);
		Assert.AreEqual("notes", File.ReadAllText(Path.Combine(local, "notes.txt")));
		Assert.IsFalse(File.Exists(Path.Combine(local, "en-cours.txt" + ShareAccess.PartialExtension)));

		// Nothing changed: nothing to copy
		subscription = subscription with { LastSync = DateTimeOffset.UtcNow };
		var second = await ShareSync.RunAsync(reader, peer, subscription).WaitAsync(Timeout);
		Assert.AreEqual(0, second.Changed);

		// The peer changes notes.txt, the local user changes rdc.bin which the peer changes too
		File.WriteAllText(Path.Combine(folder, "notes.txt"), "notes v2");
		File.SetLastWriteTimeUtc(Path.Combine(folder, "notes.txt"), DateTime.UtcNow.AddMinutes(-1));
		File.WriteAllText(Path.Combine(folder, "Plans", "Niveaux", "rdc.bin"), "distant");
		var localPlan = Path.Combine(local, "Plans", "Niveaux", "rdc.bin");
		File.WriteAllText(localPlan, "local");
		File.SetLastWriteTimeUtc(localPlan, DateTime.UtcNow.AddMinutes(5));

		var third = await ShareSync.RunAsync(reader, peer, subscription).WaitAsync(Timeout);
		Assert.AreEqual(1, third.Downloaded);
		Assert.AreEqual(1, third.Conflicts);
		Assert.AreEqual("notes v2", File.ReadAllText(Path.Combine(local, "notes.txt")));
		Assert.AreEqual("local", File.ReadAllText(localPlan));
		Assert.AreEqual("distant", File.ReadAllText(Path.Combine(local, "Plans", "Niveaux", "rdc (Alice).bin")));
	}

	[TestMethod]
	public void StoreKeepsSharesAndSubscriptions()
	{
		var path = Path.Combine(_root, "config", "shares.json");
		var share = new SharedFolder(Guid.NewGuid(), "Photos", _root, [Guid.NewGuid()]);
		var subscription = new ShareSubscription(Guid.NewGuid(), Guid.NewGuid(), "Alice", Guid.NewGuid(), "Plans", _root, DateTimeOffset.UnixEpoch);
		var store = new ShareStore(path);
		store.Save(share);
		store.Save(subscription);

		var reloaded = new ShareStore(path);
		Assert.AreEqual("Photos", reloaded.Shares.Single().Name);
		CollectionAssert.AreEqual(share.AllowedPeers.ToArray(), reloaded.Shares.Single().AllowedPeers.ToArray());
		Assert.AreEqual(subscription, reloaded.Subscriptions.Single());

		reloaded.RemoveShare(share.Id);
		Assert.AreEqual(0, new ShareStore(path).Shares.Count);
	}

	[TestMethod]
	public void PlanSkipsUnchangedFiles()
	{
		var local = Directory.CreateDirectory(Path.Combine(_root, "plan")).FullName;
		var file = Path.Combine(local, "a.txt");
		File.WriteAllText(file, "abc");
		var time = File.GetLastWriteTimeUtc(file);
		var remote = new[]
		{
			new ShareEntry { RelativePath = "a.txt", Length = 3, Modified = ShareAccess.ToUnix(time.AddSeconds(1)) },
			new ShareEntry { RelativePath = "b.txt", Length = 1, Modified = 0 },
			new ShareEntry { RelativePath = "../c.txt", Length = 1, Modified = 0 },
		};

		var plan = ShareSync.Plan(remote, local, null);

		Assert.AreEqual("b.txt", plan.Single().Remote.RelativePath);
		Assert.AreEqual(SyncAction.Download, plan.Single().Action);
	}
}
