// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Text;

namespace Nexus.Cloud.Tests;

[TestClass]
public sealed class WebDavTests
{
	[TestMethod]
	public void ParsesMultiStatus()
	{
		const string xml = """
			<?xml version="1.0" encoding="utf-8"?>
			<d:multistatus xmlns:d="DAV:">
			  <d:response><d:href>/remote.php/dav/files/r/</d:href>
			    <d:propstat><d:prop><d:resourcetype><d:collection/></d:resourcetype></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>
			  <d:response><d:href>http://server/remote.php/dav/files/r/Mes%20documents/</d:href>
			    <d:propstat><d:prop><d:resourcetype><d:collection/></d:resourcetype><d:getlastmodified>Wed, 16 Dec 2026 10:00:00 GMT</d:getlastmodified></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat>
			    <d:propstat><d:prop><d:getcontentlength/></d:prop><d:status>HTTP/1.1 404 Not Found</d:status></d:propstat></d:response>
			  <d:response><d:href>rapport%C3%A9.pdf</d:href>
			    <d:propstat><d:prop><d:resourcetype/><d:getcontentlength>1234</d:getcontentlength></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>
			</d:multistatus>
			""";

		var entries = WebDavMultiStatus.Parse(new MemoryStream(Encoding.UTF8.GetBytes(xml)), new Uri("http://server/remote.php/dav/files/r/"));

		Assert.HasCount(3, entries);
		Assert.AreEqual("/remote.php/dav/files/r", entries[0].Path);
		Assert.AreEqual("Mes documents", entries[1].Name);
		Assert.IsTrue(entries[1].IsDirectory);
		Assert.AreEqual(2026, entries[1].Modified?.Year);
		Assert.AreEqual("rapporté.pdf", entries[2].Name);
		Assert.AreEqual("/remote.php/dav/files/r/rapporté.pdf", entries[2].Path);
		Assert.AreEqual(1234L, entries[2].Size);
		Assert.IsFalse(entries[2].IsDirectory);
	}

	[TestMethod]
	public void RefusesDtd()
	{
		const string xml = """<?xml version="1.0"?><!DOCTYPE x [<!ENTITY e "boom">]><d:multistatus xmlns:d="DAV:"/>""";
		Assert.ThrowsExactly<System.Xml.XmlException>(() => WebDavMultiStatus.Parse(new MemoryStream(Encoding.UTF8.GetBytes(xml)), new Uri("http://s/")));
	}

	[TestMethod]
	public async Task WrongPasswordIsRefused()
	{
		using var server = new FakeWebDavServer();
		Directory.CreateDirectory(Path.Combine(server.Root));
		await using var client = RemoteFileSystemFactory.Create(server.Connection(), "wrong", null);
		await Assert.ThrowsExactlyAsync<UnauthorizedAccessException>(() => client.ConnectAsync());
	}

	[TestMethod]
	public async Task BrowsesCopiesRenamesAndDeletes()
	{
		using var server = new FakeWebDavServer();
		var local = Path.Combine(Path.GetTempPath(), "nexus-dav-local-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(local, "Envoi", "Sous dossier"));
		File.WriteAllText(Path.Combine(local, "Envoi", "a.txt"), "bonjour");
		File.WriteAllBytes(Path.Combine(local, "Envoi", "Sous dossier", "b é.bin"), new byte[300_000]);

		try
		{
			await using var client = RemoteFileSystemFactory.Create(server.Connection(), FakeWebDavServer.Password, null);
			await client.ConnectAsync();

			// Upload twice: the second copy gets a free name.
			RemoteTransferProgress? last = null;
			var progress = new SyncProgress(p => last = p);
			var first = await RemoteTransfer.UploadAsync(client, [Path.Combine(local, "Envoi")], "/dav", progress);
			var second = await RemoteTransfer.UploadAsync(client, [Path.Combine(local, "Envoi")], "/dav");
			Assert.AreEqual("/dav/Envoi", first.Single());
			Assert.AreEqual("/dav/Envoi (2)", second.Single());
			Assert.IsNotNull(last);
			Assert.AreEqual(2, last.FilesDone);
			Assert.AreEqual(100d, last.Percent);

			var root = await client.ListAsync("/dav");
			CollectionAssert.AreEqual(new[] { "Envoi", "Envoi (2)" }, root.Select(e => e.Name).ToArray());

			var envoi = await client.ListAsync("/dav/Envoi");
			Assert.AreEqual("Sous dossier", envoi[0].Name);
			Assert.IsTrue(envoi[0].IsDirectory);
			Assert.AreEqual(7L, envoi.Single(e => e.Name == "a.txt").Size);

			await client.RenameAsync("/dav/Envoi (2)", "/dav/Copie");
			await client.CreateDirectoryAsync("/dav/Vide");
			await client.DeleteAsync(root[0]);
			CollectionAssert.AreEqual(new[] { "Copie", "Vide" }, (await client.ListAsync("/dav")).Select(e => e.Name).ToArray());

			// Download a folder.
			var target = Path.Combine(local, "Recu");
			var created = await RemoteTransfer.DownloadAsync(client, (await client.ListAsync("/dav")).Where(e => e.Name == "Copie"), target);
			Assert.AreEqual(Path.Combine(target, "Copie"), created.Single());
			Assert.AreEqual("bonjour", File.ReadAllText(Path.Combine(target, "Copie", "a.txt")));
			Assert.AreEqual(300_000L, new FileInfo(Path.Combine(target, "Copie", "Sous dossier", "b é.bin")).Length);
			Assert.IsEmpty(Directory.GetFiles(target, "*.nexuspart", SearchOption.AllDirectories));
		}
		finally
		{
			Directory.Delete(local, recursive: true);
		}
	}

	private sealed class SyncProgress(Action<RemoteTransferProgress> report) : IProgress<RemoteTransferProgress>
	{
		public void Report(RemoteTransferProgress value)
			=> report(value);
	}
}
