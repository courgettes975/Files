// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Security.Cryptography.X509Certificates;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nexus.Network.Security;
using Nexus.Network.Transfer;

namespace Nexus.Network.Tests;

[TestClass]
public sealed class PairingTests
{
	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

	private sealed record Node(LanNode Lan, InMemoryTrustStore Trust, X509Certificate2 Certificate) : IAsyncDisposable
	{
		public async ValueTask DisposeAsync()
		{
			await Lan.DisposeAsync();
			Certificate.Dispose();
		}
	}

	private static Node CreateNode(string name)
	{
		var id = Guid.NewGuid();
		var certificate = NodeCertificate.Create(id);
		var trust = new InMemoryTrustStore();
		var lan = new LanNode(new LocalIdentity(id, name, name + "-PC"), new TlsConnectionSecurity(certificate), trust, port: 0);
		lan.Start();
		return new Node(lan, trust, certificate);
	}

	/// <summary>The responder accepts and shows its code; the initiator's user types what <paramref name="typeCode"/> returns.</summary>
	private static async Task<(PairingResult Result, string? ShownCode)> PairAsync(Node initiator, Node responder, Func<string, string?> typeCode, bool accept = true)
	{
		var shown = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
		responder.Lan.PairingRequestHandler = (request, _) =>
		{
			shown.TrySetResult(request.Code);
			return Task.FromResult(accept);
		};

		var result = await initiator.Lan.PairAsync(LanNodeTests.PeerOf(responder.Lan), async ct => typeCode(await shown.Task.WaitAsync(ct))).WaitAsync(Timeout);
		return (result, shown.Task.IsCompleted ? shown.Task.Result : null);
	}

	[TestMethod]
	public void CodeHasSixDigitsAndDependsOnEveryInput()
	{
		var a = PairingCode.CreateNonce();
		var b = PairingCode.CreateNonce();
		var code = PairingCode.Compute("aa", "bb", a, b);

		Assert.MatchesRegex("^[0-9]{6}$", code);
		Assert.AreEqual(code, PairingCode.Compute("AA", "BB", a, b));
		Assert.AreNotEqual(code, PairingCode.Compute("bb", "aa", a, b));
		Assert.IsTrue(PairingCode.AreEqual(code, code[..3] + " " + code[3..]));
		Assert.IsTrue(PairingCode.MatchesCommitment(a, PairingCode.Commit(a)));
		Assert.IsFalse(PairingCode.MatchesCommitment(b, PairingCode.Commit(a)));
	}

	[TestMethod]
	public async Task UnpairedPeerCannotChat()
	{
		await using var alice = CreateNode("Alice");
		await using var bob = CreateNode("Bob");

		await Assert.ThrowsExactlyAsync<PeerNotPairedException>(() => bob.Lan.SendChatAsync(LanNodeTests.PeerOf(alice.Lan), "salut"));
	}

	[TestMethod]
	public async Task PairedPeersChatAndTransferOverTls()
	{
		await using var alice = CreateNode("Alice");
		await using var bob = CreateNode("Bob");

		var (result, code) = await PairAsync(bob, alice, shown => shown);

		Assert.AreEqual(PairingResult.Paired, result);
		Assert.IsNotNull(code);
		Assert.IsTrue(alice.Trust.IsTrusted(bob.Lan.Identity.Id, NodeCertificate.GetFingerprint(bob.Certificate)));
		Assert.IsTrue(bob.Trust.IsTrusted(alice.Lan.Identity.Id, NodeCertificate.GetFingerprint(alice.Certificate)));

		var received = new TaskCompletionSource<ChatMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
		alice.Lan.ChatReceived += (_, m) => received.TrySetResult(m);
		await bob.Lan.SendChatAsync(LanNodeTests.PeerOf(alice.Lan), "message chiffre");
		Assert.AreEqual("message chiffre", (await received.Task.WaitAsync(Timeout)).Text);

		var root = Directory.CreateTempSubdirectory("nexus-tls").FullName;
		try
		{
			var file = Path.Combine(root, "plan.txt");
			File.WriteAllText(file, "contenu");
			var destination = Path.Combine(root, "recus");
			alice.Lan.TransferRequestHandler = (_, _) => Task.FromResult<string?>(destination);

			var transfer = await bob.Lan.SendFilesAsync(LanNodeTests.PeerOf(alice.Lan), [file]).WaitAsync(Timeout);

			Assert.AreEqual(TransferStatus.Completed, transfer.Status, transfer.Error);
			Assert.AreEqual("contenu", File.ReadAllText(Path.Combine(destination, "plan.txt")));
		}
		finally
		{
			Directory.Delete(root, true);
		}
	}

	[TestMethod]
	public async Task WrongCodeDoesNotPair()
	{
		await using var alice = CreateNode("Alice");
		await using var bob = CreateNode("Bob");

		var (result, code) = await PairAsync(bob, alice, shown => shown == "000000" ? "111111" : "000000");

		Assert.AreEqual(PairingResult.WrongCode, result);
		Assert.IsEmpty(alice.Trust.GetAll());
		Assert.IsEmpty(bob.Trust.GetAll());
	}

	[TestMethod]
	public async Task RefusedPairingDoesNotPair()
	{
		await using var alice = CreateNode("Alice");
		await using var bob = CreateNode("Bob");

		var (result, _) = await PairAsync(bob, alice, shown => shown, accept: false);

		Assert.AreEqual(PairingResult.Rejected, result);
		Assert.IsEmpty(alice.Trust.GetAll());
		Assert.IsEmpty(bob.Trust.GetAll());
	}

	[TestMethod]
	public async Task ChangedCertificateIsNotTrusted()
	{
		await using var alice = CreateNode("Alice");
		await using var bob = CreateNode("Bob");
		await PairAsync(bob, alice, shown => shown);

		// Same identity, new certificate: as if another machine claimed Alice's id
		using var otherCertificate = NodeCertificate.Create(alice.Lan.Identity.Id);
		await using var impostor = new LanNode(alice.Lan.Identity, new TlsConnectionSecurity(otherCertificate), new InMemoryTrustStore(alice.Trust.GetAll()), port: 0);
		impostor.Start();

		await Assert.ThrowsExactlyAsync<PeerNotPairedException>(() => bob.Lan.SendChatAsync(LanNodeTests.PeerOf(impostor), "salut"));
	}

	[TestMethod]
	public void CertificateSurvivesExport()
	{
		using var certificate = NodeCertificate.Create(Guid.NewGuid());
		using var loaded = NodeCertificate.Load(NodeCertificate.Export(certificate));

		Assert.IsTrue(loaded.HasPrivateKey);
		Assert.AreEqual(NodeCertificate.GetFingerprint(certificate), NodeCertificate.GetFingerprint(loaded));
	}
}
