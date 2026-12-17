// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Security.Cryptography;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nexus.Network.Security;
using Nexus.Network.Transfer;

namespace Nexus.Network.Tests;

[TestClass]
public sealed class ClipboardTests
{
	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

	private static LanNode CreateNode(string name)
	{
		var node = new LanNode(new LocalIdentity(Guid.NewGuid(), name, name + "-PC"), PlainConnectionSecurity.Instance, new InMemoryTrustStore(), port: 0);
		node.Start();
		return node;
	}

	[TestMethod]
	public async Task TextAndImageAreDelivered()
	{
		await using var receiver = CreateNode("Alice");
		await using var sender = CreateNode("Bob");
		var received = new TaskCompletionSource<ClipboardMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
		receiver.ClipboardReceived += (_, m) => received.TrySetResult(m);
		var image = RandomNumberGenerator.GetBytes(500_000);

		await sender.SendClipboardAsync(LanNodeTests.PeerOf(receiver), new ClipboardContent("ref. 2025-118", image)).WaitAsync(Timeout);

		var message = await received.Task.WaitAsync(Timeout);
		Assert.AreEqual("ref. 2025-118", message.Content.Text);
		CollectionAssert.AreEqual(image, message.Content.ImagePng);
		Assert.AreEqual("Bob", message.SenderName);
	}

	[TestMethod]
	public async Task TextOnlyIsDelivered()
	{
		await using var receiver = CreateNode("Alice");
		await using var sender = CreateNode("Bob");
		var received = new TaskCompletionSource<ClipboardMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
		receiver.ClipboardReceived += (_, m) => received.TrySetResult(m);

		await sender.SendClipboardAsync(LanNodeTests.PeerOf(receiver), new ClipboardContent("bonjour", null)).WaitAsync(Timeout);

		var message = await received.Task.WaitAsync(Timeout);
		Assert.AreEqual("bonjour", message.Content.Text);
		Assert.IsNull(message.Content.ImagePng);
	}

	[TestMethod]
	public async Task RefusedWhenReceiverDoesNotListen()
	{
		await using var receiver = CreateNode("Alice");
		await using var sender = CreateNode("Bob");

		await Assert.ThrowsExactlyAsync<IOException>(() => sender.SendClipboardAsync(LanNodeTests.PeerOf(receiver), new ClipboardContent("x", null)).WaitAsync(Timeout));
	}

	[TestMethod]
	public async Task InvalidContentIsRejectedBeforeSending()
	{
		await using var receiver = CreateNode("Alice");
		await using var sender = CreateNode("Bob");
		var peer = LanNodeTests.PeerOf(receiver);

		await Assert.ThrowsExactlyAsync<ArgumentException>(() => sender.SendClipboardAsync(peer, new ClipboardContent(null, null)));
		await Assert.ThrowsExactlyAsync<ArgumentException>(() => sender.SendClipboardAsync(peer, new ClipboardContent(new string('a', LanNode.MaxClipboardText + 1), null)));
	}
}
