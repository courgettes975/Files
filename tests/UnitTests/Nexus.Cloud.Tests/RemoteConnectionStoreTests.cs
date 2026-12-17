// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Nexus.Cloud.Tests;

[TestClass]
public sealed class RemoteConnectionStoreTests
{
	[TestMethod]
	public void SavesReplacesAndRemoves()
	{
		var folder = Path.Combine(Path.GetTempPath(), "nexus-store-" + Guid.NewGuid().ToString("N"));
		try
		{
			var store = new RemoteConnectionStore(folder);
			var connection = new RemoteConnection { Name = "NAS", Protocol = RemoteProtocol.Sftp, Host = "nas", UserName = "richard", StartPath = "/home" };
			store.Save(connection);
			store.Save(connection with { TrustedFingerprint = "SHA256:AA" });
			store.Save(new RemoteConnection { Name = "Site", Protocol = RemoteProtocol.Ftps, Host = "ftp.example" });

			var reloaded = new RemoteConnectionStore(folder);
			Assert.HasCount(2, reloaded.Connections);
			var nas = reloaded.Connections.Single(c => c.Id == connection.Id);
			Assert.AreEqual(RemoteProtocol.Sftp, nas.Protocol);
			Assert.AreEqual("SHA256:AA", nas.TrustedFingerprint);
			Assert.AreEqual(22, nas.EffectivePort);
			Assert.DoesNotContain("password", File.ReadAllText(Path.Combine(folder, "connections.json")), StringComparison.OrdinalIgnoreCase);

			reloaded.Remove(connection.Id);
			Assert.HasCount(1, new RemoteConnectionStore(folder).Connections);
		}
		finally
		{
			Directory.Delete(folder, recursive: true);
		}
	}

	[TestMethod]
	public void DamagedFileGivesEmptyList()
	{
		var folder = Path.Combine(Path.GetTempPath(), "nexus-store-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(folder);
		try
		{
			File.WriteAllText(Path.Combine(folder, "connections.json"), "{ not json");
			Assert.HasCount(0, new RemoteConnectionStore(folder).Connections);
		}
		finally
		{
			Directory.Delete(folder, recursive: true);
		}
	}
}
