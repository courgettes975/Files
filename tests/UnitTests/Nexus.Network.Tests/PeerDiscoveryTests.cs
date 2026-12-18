// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Net;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nexus.Network.Discovery;

namespace Nexus.Network.Tests;

[TestClass]
public sealed class PeerDiscoveryTests
{
	private sealed class ManualTimeProvider : TimeProvider
	{
		public DateTimeOffset Now { get; set; } = new(2026, 12, 17, 8, 0, 0, TimeSpan.Zero);

		public override DateTimeOffset GetUtcNow()
			=> Now;
	}

	[TestMethod]
	public void BeaconFromOtherPeerIsRecorded()
	{
		var local = new PeerDiscovery(new LocalIdentity(Guid.NewGuid(), "Moi", "PC-1"));
		var remote = new PeerDiscovery(new LocalIdentity(Guid.NewGuid(), "Richard", "RLConcept"), servicePort: 50000);
		PeerInfo? found = null;
		local.PeerFound += (_, p) => found = p;

		var peer = local.HandleBeacon(remote.CreateBeacon(), IPAddress.Parse("192.168.1.20"));

		Assert.IsNotNull(peer);
		Assert.AreEqual("Richard", peer.DisplayName);
		Assert.AreEqual("RLConcept", peer.MachineName);
		Assert.AreEqual(50000, peer.Port);
		Assert.AreEqual(peer, found);
		Assert.HasCount(1, local.Peers);
	}

	[TestMethod]
	public void OwnAndInvalidBeaconsAreIgnored()
	{
		var local = new PeerDiscovery(new LocalIdentity(Guid.NewGuid(), "Moi", "PC-1"));

		Assert.IsNull(local.HandleBeacon(local.CreateBeacon(), IPAddress.Loopback));
		Assert.IsNull(local.HandleBeacon(Encoding.UTF8.GetBytes("not json"), IPAddress.Loopback));
		Assert.IsNull(local.HandleBeacon(Encoding.UTF8.GetBytes("{\"version\":99}"), IPAddress.Loopback));
		Assert.IsEmpty(local.Peers);
	}

	[TestMethod]
	public void HostileBeaconsAreCleanedAndCapped()
	{
		var local = new PeerDiscovery(new LocalIdentity(Guid.NewGuid(), "Moi", "PC-1"));

		var nullNames = local.HandleBeacon(Encoding.UTF8.GetBytes($"{{\"version\":1,\"id\":\"{Guid.NewGuid()}\",\"displayName\":null,\"machineName\":\"{new string('x', 5000)}\",\"port\":1}}"), IPAddress.Loopback);
		Assert.IsNotNull(nullNames);
		Assert.AreEqual("?", nullNames.DisplayName);
		Assert.AreEqual(PeerDiscovery.MaxNameLength, nullNames.MachineName.Length);

		for (var i = 0; i < PeerDiscovery.MaxPeers * 2; i++)
			local.HandleBeacon(new PeerDiscovery(new LocalIdentity(Guid.NewGuid(), "P", "M")).CreateBeacon(), IPAddress.Loopback);

		Assert.HasCount(PeerDiscovery.MaxPeers, local.Peers);
	}

	[TestMethod]
	public void RepeatedBeaconDoesNotRaiseAgain()
	{
		var local = new PeerDiscovery(new LocalIdentity(Guid.NewGuid(), "Moi", "PC-1"));
		var beacon = new PeerDiscovery(new LocalIdentity(Guid.NewGuid(), "Richard", "RLConcept")).CreateBeacon();
		var count = 0;
		local.PeerFound += (_, _) => count++;

		local.HandleBeacon(beacon, IPAddress.Parse("192.168.1.20"));
		local.HandleBeacon(beacon, IPAddress.Parse("192.168.1.20"));
		local.HandleBeacon(beacon, IPAddress.Parse("192.168.1.21"));

		Assert.AreEqual(2, count);
	}

	[TestMethod]
	public void SilentPeerIsRemoved()
	{
		var time = new ManualTimeProvider();
		var local = new PeerDiscovery(new LocalIdentity(Guid.NewGuid(), "Moi", "PC-1"), timeProvider: time);
		var beacon = new PeerDiscovery(new LocalIdentity(Guid.NewGuid(), "Richard", "RLConcept")).CreateBeacon();
		PeerInfo? lost = null;
		local.PeerLost += (_, p) => lost = p;

		local.HandleBeacon(beacon, IPAddress.Parse("192.168.1.20"));
		time.Now += NetworkDefaults.PeerTimeout - TimeSpan.FromSeconds(1);
		local.PruneExpiredPeers();
		Assert.IsNull(lost);

		time.Now += TimeSpan.FromSeconds(2);
		local.PruneExpiredPeers();
		Assert.IsNotNull(lost);
		Assert.IsEmpty(local.Peers);
	}
}
