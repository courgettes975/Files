// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Net;
using System.Security.Cryptography;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nexus.Network.Security;
using Nexus.Network.Transfer;

namespace Nexus.Network.Tests;

[TestClass]
public sealed class LanNodeTests
{
	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

	private string _root = string.Empty;

	[TestInitialize]
	public void Initialize()
		=> _root = Directory.CreateTempSubdirectory("nexus-node").FullName;

	[TestCleanup]
	public void Cleanup()
		=> Directory.Delete(_root, true);

	private static LanNode CreateNode(string name)
	{
		var node = new LanNode(new LocalIdentity(Guid.NewGuid(), name, name + "-PC"), PlainConnectionSecurity.Instance, new InMemoryTrustStore(), port: 0);
		node.Start();
		return node;
	}

	internal static PeerInfo PeerOf(LanNode node)
		=> new(node.Identity.Id, node.Identity.DisplayName, node.Identity.MachineName, IPAddress.Loopback, node.LocalPort, DateTimeOffset.Now);

	[TestMethod]
	public async Task ChatMessageIsDelivered()
	{
		await using var receiver = CreateNode("Alice");
		await using var sender = CreateNode("Bob");
		var received = new TaskCompletionSource<ChatMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
		receiver.ChatReceived += (_, m) => received.TrySetResult(m);

		await sender.SendChatAsync(PeerOf(receiver), "Bonjour, le plan est pret");

		var message = await received.Task.WaitAsync(Timeout);
		Assert.AreEqual("Bonjour, le plan est pret", message.Text);
		Assert.AreEqual("Bob", message.SenderName);
	}

	[TestMethod]
	public async Task FilesAndFoldersAreTransferred()
	{
		var source = Directory.CreateDirectory(Path.Combine(_root, "source", "Projet")).FullName;
		Directory.CreateDirectory(Path.Combine(source, "Plans"));
		var big = RandomNumberGenerator.GetBytes(3 * 1024 * 1024 + 17);
		File.WriteAllBytes(Path.Combine(source, "Plans", "rdc.bin"), big);
		File.WriteAllText(Path.Combine(source, "notes.txt"), "notes");
		File.WriteAllBytes(Path.Combine(source, "vide.txt"), []);
		var destination = Path.Combine(_root, "recus");

		await using var receiver = CreateNode("Alice");
		await using var sender = CreateNode("Bob");
		TransferRequest? request = null;
		receiver.TransferRequestHandler = (r, _) =>
		{
			request = r;
			return Task.FromResult<string?>(destination);
		};
		var received = new TaskCompletionSource<TransferResult>(TaskCreationOptions.RunContinuationsAsynchronously);
		receiver.TransferReceived += (_, r) => received.TrySetResult(r);

		var result = await sender.SendFilesAsync(PeerOf(receiver), [source]).WaitAsync(Timeout);
		var receiveResult = await received.Task.WaitAsync(Timeout);

		Assert.AreEqual(TransferStatus.Completed, result.Status, result.Error);
		Assert.AreEqual(TransferStatus.Completed, receiveResult.Status, receiveResult.Error);
		Assert.IsNotNull(request);
		Assert.AreEqual("Bob", request.SenderName);
		Assert.AreEqual(big.Length + 5L, request.TotalLength);
		CollectionAssert.AreEqual(big, File.ReadAllBytes(Path.Combine(destination, "Projet", "Plans", "rdc.bin")));
		Assert.AreEqual("notes", File.ReadAllText(Path.Combine(destination, "Projet", "notes.txt")));
		Assert.IsTrue(File.Exists(Path.Combine(destination, "Projet", "vide.txt")));
		Assert.IsEmpty(Directory.GetFiles(destination, "*.nexuspart", SearchOption.AllDirectories));
	}

	[TestMethod]
	public async Task ExistingFileIsNotOverwritten()
	{
		var file = Path.Combine(_root, "plan.txt");
		File.WriteAllText(file, "nouveau");
		var destination = Directory.CreateDirectory(Path.Combine(_root, "recus")).FullName;
		File.WriteAllText(Path.Combine(destination, "plan.txt"), "ancien");

		await using var receiver = CreateNode("Alice");
		await using var sender = CreateNode("Bob");
		receiver.TransferRequestHandler = (_, _) => Task.FromResult<string?>(destination);

		var result = await sender.SendFilesAsync(PeerOf(receiver), [file]).WaitAsync(Timeout);

		Assert.AreEqual(TransferStatus.Completed, result.Status, result.Error);
		Assert.AreEqual("ancien", File.ReadAllText(Path.Combine(destination, "plan.txt")));
		Assert.AreEqual("nouveau", File.ReadAllText(Path.Combine(destination, "plan (2).txt")));
	}

	[TestMethod]
	public async Task DeclinedTransferSendsNothing()
	{
		var file = Path.Combine(_root, "plan.txt");
		File.WriteAllText(file, "x");

		await using var receiver = CreateNode("Alice");
		await using var sender = CreateNode("Bob");
		receiver.TransferRequestHandler = (_, _) => Task.FromResult<string?>(null);

		var result = await sender.SendFilesAsync(PeerOf(receiver), [file]).WaitAsync(Timeout);

		Assert.AreEqual(TransferStatus.Rejected, result.Status);
		Assert.IsEmpty(result.Files);
	}

	[TestMethod]
	public async Task UnansweredOfferTimesOut()
	{
		var file = Path.Combine(_root, "plan.txt");
		File.WriteAllText(file, "x");

		await using var receiver = CreateNode("Alice");
		await using var sender = CreateNode("Bob");
		receiver.OfferTimeout = TimeSpan.FromMilliseconds(300);
		receiver.TransferRequestHandler = async (_, ct) =>
		{
			await Task.Delay(System.Threading.Timeout.Infinite, ct);
			return null;
		};

		var result = await sender.SendFilesAsync(PeerOf(receiver), [file]).WaitAsync(Timeout);

		Assert.AreEqual(TransferStatus.Rejected, result.Status);
	}

	[TestMethod]
	public async Task GarbageConnectionDoesNotStopTheNode()
	{
		await using var receiver = CreateNode("Alice");
		await using var sender = CreateNode("Bob");

		using (var client = new System.Net.Sockets.TcpClient())
		{
			await client.ConnectAsync(PeerOf(receiver).EndPoint);
			await client.GetStream().WriteAsync(new byte[] { 0x7F, 0xFF, 0xFF, 0xFF, 1, 2, 3 });
		}

		var received = new TaskCompletionSource<ChatMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
		receiver.ChatReceived += (_, m) => received.TrySetResult(m);
		await sender.SendChatAsync(PeerOf(receiver), "toujours la ?");

		Assert.AreEqual("toujours la ?", (await received.Task.WaitAsync(Timeout)).Text);
	}
}
