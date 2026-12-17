// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nexus.Network.Security;

namespace Nexus.Network.Tests;

[TestClass]
public sealed class LanProfileTests
{
	private string _folder = string.Empty;

	[TestInitialize]
	public void Initialize()
		=> _folder = Path.Combine(Path.GetTempPath(), "nexus-profile-" + Guid.NewGuid().ToString("N"));

	[TestCleanup]
	public void Cleanup()
	{
		if (Directory.Exists(_folder))
			Directory.Delete(_folder, true);
	}

	[TestMethod]
	public void ProfileSurvivesReload()
	{
		Guid id;
		string fingerprint;
		var peer = new TrustedPeer(Guid.NewGuid(), "abcd", "Richard", "RLConcept", DateTimeOffset.Now);

		using (var profile = LanProfile.LoadOrCreate(_folder))
		{
			id = profile.Id;
			fingerprint = NodeCertificate.GetFingerprint(profile.Certificate);
			profile.IsEnabled = true;
			profile.TrustStore.Trust(peer);
		}

		using var reloaded = LanProfile.LoadOrCreate(_folder);

		Assert.AreEqual(id, reloaded.Id);
		Assert.AreEqual(fingerprint, NodeCertificate.GetFingerprint(reloaded.Certificate));
		Assert.IsTrue(reloaded.IsEnabled);
		Assert.IsTrue(reloaded.Certificate.HasPrivateKey);
		Assert.IsTrue(reloaded.TrustStore.IsTrusted(peer.Id, "abcd"));
	}

	[TestMethod]
	public void LostCertificateDropsPairings()
	{
		using (var profile = LanProfile.LoadOrCreate(_folder))
			profile.TrustStore.Trust(new TrustedPeer(Guid.NewGuid(), "abcd", "Richard", "RLConcept", DateTimeOffset.Now));

		File.Delete(Path.Combine(_folder, "certificate.pfx"));
		using var reloaded = LanProfile.LoadOrCreate(_folder);

		Assert.IsEmpty(reloaded.TrustStore.GetAll());
	}

	[TestMethod]
	public void CorruptedFilesAreRecreated()
	{
		Directory.CreateDirectory(_folder);
		File.WriteAllText(Path.Combine(_folder, "profile.json"), "{ not json");
		File.WriteAllText(Path.Combine(_folder, "trusted-peers.json"), "[");

		using var profile = LanProfile.LoadOrCreate(_folder);

		Assert.AreNotEqual(Guid.Empty, profile.Id);
		Assert.IsEmpty(profile.TrustStore.GetAll());
	}
}
