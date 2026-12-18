// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Security.Cryptography;
using Nexus.Network.Protocol;
using Nexus.Network.Security;

namespace Nexus.Network.Transfer;

/// <summary>
/// Receives chat messages and files from peers, and sends them.
/// One TCP connection carries one chat message or one transfer.
/// </summary>
public sealed partial class LanNode : IAsyncDisposable
{
	/// <summary>Longest chat message accepted, in characters.</summary>
	public const int MaxChatLength = 16 * 1024;

	/// <summary>Most files accepted in one transfer.</summary>
	public const int MaxFilesPerTransfer = 100_000;

	/// <summary>Most connections handled at once; more are closed at once, so a flood cannot exhaust the computer.</summary>
	public const int MaxConcurrentConnections = 64;

	/// <summary>Longest name accepted from a peer, in characters.</summary>
	public const int MaxNameLength = 128;

	private const string PartialExtension = ".nexuspart";

	/// <summary>Time a peer has to finish the TLS handshake and send its first frame.</summary>
	private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(30);

	private readonly SemaphoreSlim _connectionSlots = new(MaxConcurrentConnections, MaxConcurrentConnections);
	private readonly SemaphoreSlim _pairingSlot = new(1, 1);

	private readonly LocalIdentity _identity;
	private readonly IConnectionSecurity _security;
	private readonly ITrustStore _trustStore;
	private readonly int _port;

	private CancellationTokenSource? _cts;
	private TcpListener? _listener;
	private Task? _acceptLoop;

	public LanNode(LocalIdentity identity, IConnectionSecurity security, ITrustStore trustStore, int port = NetworkDefaults.ServicePort)
	{
		_identity = identity;
		_security = security;
		_trustStore = trustStore;
		_port = port;
	}

	public LocalIdentity Identity
		=> _identity;

	/// <summary>Raised when a chat message arrives.</summary>
	public event EventHandler<ChatMessage>? ChatReceived;

	/// <summary>Raised while files are received.</summary>
	public event EventHandler<TransferProgress>? ReceiveProgress;

	/// <summary>Raised when an incoming transfer ends, whatever its outcome.</summary>
	public event EventHandler<TransferResult>? TransferReceived;

	/// <summary>Decides whether and where incoming files are saved. Without it, every transfer is rejected.</summary>
	public TransferRequestHandler? TransferRequestHandler { get; set; }

	/// <summary>Asks the local user to accept a pairing and shows the code. Without it, every pairing is refused.</summary>
	public PairingRequestHandler? PairingRequestHandler { get; set; }

	/// <summary>Raised when a peer was paired, from either side.</summary>
	public event EventHandler<TrustedPeer>? PeerPaired;

	/// <summary>How long a sender waits for the receiving user to accept a transfer or a pairing.</summary>
	public TimeSpan OfferTimeout { get; set; } = TimeSpan.FromMinutes(5);

	/// <summary>Port actually listened on; useful when the node was created with port 0.</summary>
	public int LocalPort
		=> (_listener?.LocalEndpoint as IPEndPoint)?.Port ?? _port;

	public void Start()
	{
		if (_cts is not null)
			return;

		_cts = new CancellationTokenSource();
		_listener = new TcpListener(IPAddress.Any, _port);
		_listener.Start();
		_acceptLoop = AcceptLoopAsync(_listener, _cts.Token);
	}

	public async Task StopAsync()
	{
		if (_cts is null)
			return;

		await _cts.CancelAsync().ConfigureAwait(false);
		_listener?.Stop();

		try
		{
			await (_acceptLoop ?? Task.CompletedTask).ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
		}

		_cts.Dispose();
		_cts = null;
		_listener = null;
	}

	public ValueTask DisposeAsync()
		=> new(StopAsync());

	/// <summary>Sends a chat message to a peer.</summary>
	/// <exception cref="PeerNotPairedException">The peer is not paired, or its certificate changed.</exception>
	public async Task SendChatAsync(PeerInfo peer, string text, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(text);
		if (text.Length > MaxChatLength)
			throw new ArgumentException($"Message longer than {MaxChatLength} characters.", nameof(text));

		using var client = new TcpClient();
		await using var channel = await ConnectAsync(client, peer, true, cancellationToken).ConfigureAwait(false);

		var header = CreateHeader(MessageType.Chat);
		header.Text = text;
		await FrameCodec.WriteHeaderAsync(channel.Stream, header, cancellationToken).ConfigureAwait(false);

		// Wait for the acknowledgment: closing at once can reset the connection before the peer reads the message
		using var ackCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		ackCts.CancelAfter(TimeSpan.FromSeconds(15));
		await FrameCodec.ReadHeaderAsync(channel.Stream, MessageType.ChatAck, ackCts.Token).ConfigureAwait(false);
	}

	/// <summary>Sends files and folders to a peer, once its user accepts them.</summary>
	public async Task<TransferResult> SendFilesAsync(PeerInfo peer, IEnumerable<string> paths, IProgress<TransferProgress>? progress = null, CancellationToken cancellationToken = default)
	{
		var files = TransferPaths.Expand(paths);
		var transferId = Guid.NewGuid();
		var sent = new List<string>();

		try
		{
			using var client = new TcpClient();
			await using var channel = await ConnectAsync(client, peer, true, cancellationToken).ConfigureAwait(false);
			var stream = channel.Stream;

			var infos = files.Select(f => new TransferFileInfo { RelativePath = f.RelativePath, Length = new FileInfo(f.FullPath).Length }).ToList();
			var offer = CreateHeader(MessageType.TransferOffer);
			offer.TransferId = transferId;
			offer.Files = infos;
			await FrameCodec.WriteHeaderAsync(stream, offer, cancellationToken).ConfigureAwait(false);

			FrameHeader reply;
			using (var replyCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
			{
				// Leave the receiving side time to time out first and answer
				replyCts.CancelAfter(OfferTimeout + TimeSpan.FromSeconds(30));
				reply = await FrameCodec.ReadHeaderAsync(stream, MessageType.TransferReply, replyCts.Token).ConfigureAwait(false);
			}

			if (!reply.Accepted)
				return new TransferResult(transferId, TransferStatus.Rejected, [], reply.Text);

			var total = infos.Sum(f => f.Length);
			long transferred = 0;
			var buffer = new byte[NetworkDefaults.BufferSize];

			for (var i = 0; i < files.Count; i++)
			{
				var (fullPath, relativePath) = files[i];
				await using var source = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, NetworkDefaults.BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);

				// Send the length announced in the offer, even if the file changed since
				var length = infos[i].Length;
				var start = CreateHeader(MessageType.FileStart);
				start.TransferId = transferId;
				start.RelativePath = relativePath;
				start.Length = length;
				await FrameCodec.WriteHeaderAsync(stream, start, cancellationToken).ConfigureAwait(false);

				using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
				var remaining = length;
				while (remaining > 0)
				{
					var read = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), cancellationToken).ConfigureAwait(false);
					if (read == 0)
						throw new IOException($"File shrank while being sent: {fullPath}");

					hash.AppendData(buffer, 0, read);
					await stream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
					remaining -= read;
					transferred += read;
					progress?.Report(new TransferProgress(transferId, relativePath, transferred, total));
				}

				var end = CreateHeader(MessageType.FileEnd);
				end.TransferId = transferId;
				end.Sha256 = Convert.ToHexStringLower(hash.GetHashAndReset());
				await FrameCodec.WriteHeaderAsync(stream, end, cancellationToken).ConfigureAwait(false);
				sent.Add(fullPath);
			}

			var done = CreateHeader(MessageType.TransferEnd);
			done.TransferId = transferId;
			await FrameCodec.WriteHeaderAsync(stream, done, cancellationToken).ConfigureAwait(false);

			// The receiver confirms once every file is verified and in place
			var confirmation = await FrameCodec.ReadHeaderAsync(stream, MessageType.TransferEnd, cancellationToken).ConfigureAwait(false);
			return confirmation.Accepted
				? new TransferResult(transferId, TransferStatus.Completed, sent)
				: new TransferResult(transferId, TransferStatus.Failed, sent, confirmation.Text);
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			return new TransferResult(transferId, TransferStatus.Cancelled, sent);
		}
		catch (Exception ex) when (ex is IOException or SocketException or InvalidDataException or OperationCanceledException or System.Security.Authentication.AuthenticationException)
		{
			return new TransferResult(transferId, TransferStatus.Failed, sent, ex.Message);
		}
	}

	/// <summary>
	/// Pairs with a peer. The peer's user accepts and sees a code, which the local user types in <paramref name="codeProvider"/>.
	/// </summary>
	/// <param name="codeProvider">Asks the local user for the code shown on the peer; returns null if cancelled.</param>
	public async Task<PairingResult> PairAsync(PeerInfo peer, Func<CancellationToken, Task<string?>> codeProvider, CancellationToken cancellationToken = default)
	{
		try
		{
			using var client = new TcpClient();
			await using var channel = await ConnectAsync(client, peer, false, cancellationToken).ConfigureAwait(false);
			var stream = channel.Stream;
			if (channel.LocalFingerprint is null || channel.RemoteFingerprint is null)
				return PairingResult.Failed;

			var nonce = PairingCode.CreateNonce();
			var request = CreateHeader(MessageType.PairRequest);
			request.Commitment = PairingCode.Commit(nonce);
			await FrameCodec.WriteHeaderAsync(stream, request, cancellationToken).ConfigureAwait(false);

			FrameHeader responderNonce;
			using (var replyCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
			{
				replyCts.CancelAfter(TimeSpan.FromSeconds(30));
				responderNonce = await FrameCodec.ReadHeaderAsync(stream, MessageType.PairNonce, replyCts.Token).ConfigureAwait(false);
			}

			if (responderNonce.SenderId != peer.Id || !TryParseNonce(responderNonce.Nonce, out var peerNonce))
				return PairingResult.Failed;

			var reveal = CreateHeader(MessageType.PairNonce);
			reveal.Nonce = Convert.ToHexStringLower(nonce);
			await FrameCodec.WriteHeaderAsync(stream, reveal, cancellationToken).ConfigureAwait(false);

			var code = PairingCode.Compute(channel.LocalFingerprint, channel.RemoteFingerprint, nonce, peerNonce);

			// The peer's user may refuse while the local user is still typing: listen for the result meanwhile
			using var resultCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			resultCts.CancelAfter(OfferTimeout + TimeSpan.FromSeconds(30));
			var resultTask = FrameCodec.ReadHeaderAsync(stream, MessageType.PairResult, resultCts.Token);

			// Observe the read whatever happens below, so an early return never leaves it faulted and unobserved
			_ = resultTask.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

			using var codeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			codeCts.CancelAfter(OfferTimeout);
			var codeTask = codeProvider(codeCts.Token);

			await Task.WhenAny(resultTask, codeTask).ConfigureAwait(false);
			if (resultTask.IsCompleted)
			{
				await codeCts.CancelAsync().ConfigureAwait(false);
				_ = codeTask.ContinueWith(static t => _ = t.Exception, TaskScheduler.Default);
				await resultTask.ConfigureAwait(false);
				return PairingResult.Rejected;
			}

			string? typed;
			try
			{
				typed = await codeTask.ConfigureAwait(false);
			}
			catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
			{
				typed = null;
			}

			var matches = PairingCode.AreEqual(code, typed);
			var confirm = CreateHeader(MessageType.PairConfirm);
			confirm.Accepted = matches;
			await FrameCodec.WriteHeaderAsync(stream, confirm, cancellationToken).ConfigureAwait(false);

			var result = await resultTask.ConfigureAwait(false);

			if (!matches)
				return typed is null ? PairingResult.Cancelled : PairingResult.WrongCode;

			if (!result.Accepted)
				return PairingResult.Rejected;

			var trusted = new TrustedPeer(peer.Id, channel.RemoteFingerprint, peer.DisplayName, peer.MachineName, DateTimeOffset.Now);
			_trustStore.Trust(trusted);
			PeerPaired?.Invoke(this, trusted);
			return PairingResult.Paired;
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			return PairingResult.Cancelled;
		}
		catch (Exception ex) when (ex is IOException or SocketException or InvalidDataException or OperationCanceledException or System.Security.Authentication.AuthenticationException)
		{
			return PairingResult.Failed;
		}
	}

	private async Task<SecureChannel> ConnectAsync(TcpClient client, PeerInfo peer, bool requireTrust, CancellationToken cancellationToken)
	{
		await client.ConnectAsync(peer.EndPoint, cancellationToken).ConfigureAwait(false);
		var channel = await _security.SecureClientStreamAsync(client.GetStream(), cancellationToken).ConfigureAwait(false);

		if (requireTrust && _security.RequiresPairing && !_trustStore.IsTrusted(peer.Id, channel.RemoteFingerprint))
		{
			await channel.DisposeAsync().ConfigureAwait(false);
			throw new PeerNotPairedException(peer);
		}

		return channel;
	}

	private static bool TryParseNonce(string? hex, out byte[] nonce)
	{
		nonce = [];
		if (hex is null || hex.Length != PairingCode.NonceLength * 2)
			return false;

		try
		{
			nonce = Convert.FromHexString(hex);
			return true;
		}
		catch (FormatException)
		{
			return false;
		}
	}

	private FrameHeader CreateHeader(MessageType type)
		=> new()
		{
			Type = type,
			SenderId = _identity.Id,
			SenderName = _identity.DisplayName,
			SenderMachine = _identity.MachineName,
		};

	private async Task AcceptLoopAsync(TcpListener listener, CancellationToken cancellationToken)
	{
		while (!cancellationToken.IsCancellationRequested)
		{
			TcpClient client;
			try
			{
				client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
			}
			catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
			{
				return;
			}

			if (!_connectionSlots.Wait(0))
			{
				client.Dispose();
				continue;
			}

			_ = HandleConnectionAsync(client, cancellationToken);
		}
	}

	private async Task HandleConnectionAsync(TcpClient client, CancellationToken cancellationToken)
	{
		try
		{
			using var _ = client;
			var remoteAddress = (client.Client.RemoteEndPoint as IPEndPoint)?.Address ?? IPAddress.None;
			SecureChannel channel;
			FrameHeader header;
			using (var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
			{
				// An unauthenticated peer must not hold a connection open forever
				handshakeCts.CancelAfter(HandshakeTimeout);
				channel = await _security.SecureServerStreamAsync(client.GetStream(), handshakeCts.Token).ConfigureAwait(false);
				try
				{
					header = await FrameCodec.ReadHeaderAsync(channel.Stream, handshakeCts.Token).ConfigureAwait(false);
				}
				catch
				{
					await channel.DisposeAsync().ConfigureAwait(false);
					throw;
				}
			}

			await using (channel)
				await HandleFirstFrameAsync(channel, header, remoteAddress, cancellationToken).ConfigureAwait(false);
		}
		catch (Exception)
		{
			// Never awaited: a broken or hostile connection, or a failing event handler, must not stop the node or the app
		}
		finally
		{
			_connectionSlots.Release();
		}
	}

	private async Task HandleFirstFrameAsync(SecureChannel channel, FrameHeader header, IPAddress remoteAddress, CancellationToken cancellationToken)
	{
		var stream = channel.Stream;
		if (header.Version != NetworkDefaults.ProtocolVersion || header.SenderId == Guid.Empty)
			return;

		header.SenderName = Truncate(header.SenderName);
		header.SenderMachine = Truncate(header.SenderMachine);

		if (header.Type == MessageType.PairRequest)
		{
			// One pairing at a time: a flood of requests must not pile up dialogs
			if (!_pairingSlot.Wait(0))
				return;

			try
			{
				await HandlePairingAsync(channel, header, remoteAddress, cancellationToken).ConfigureAwait(false);
			}
			finally
			{
				_pairingSlot.Release();
			}

			return;
		}

		if (_security.RequiresPairing && !_trustStore.IsTrusted(header.SenderId, channel.RemoteFingerprint))
		{
			if (header.Type == MessageType.TransferOffer)
			{
				var refusal = CreateHeader(MessageType.TransferReply);
				refusal.TransferId = header.TransferId;
				refusal.Text = "Not paired.";
				await FrameCodec.WriteHeaderAsync(stream, refusal, cancellationToken).ConfigureAwait(false);
			}

			return;
		}

		switch (header.Type)
		{
			case MessageType.Chat:
				if (HandleChat(header, remoteAddress))
					await FrameCodec.WriteHeaderAsync(stream, CreateHeader(MessageType.ChatAck), cancellationToken).ConfigureAwait(false);
				break;
			case MessageType.TransferOffer:
				await ReceiveTransferAsync(stream, header, remoteAddress, cancellationToken).ConfigureAwait(false);
				break;
			case MessageType.ClipboardPush:
				await HandleClipboardAsync(stream, header, remoteAddress, cancellationToken).ConfigureAwait(false);
				break;
			case MessageType.ShareList:
			case MessageType.ShareBrowse:
			case MessageType.ShareFileRequest:
				await HandleShareRequestAsync(stream, header, cancellationToken).ConfigureAwait(false);
				break;
		}
	}

	private static string? Truncate(string? name)
		=> name is { Length: > MaxNameLength } ? name[..MaxNameLength] : name;

	private async Task HandlePairingAsync(SecureChannel channel, FrameHeader request, IPAddress remoteAddress, CancellationToken cancellationToken)
	{
		var stream = channel.Stream;
		if (channel.LocalFingerprint is null || channel.RemoteFingerprint is null || request.Commitment is null)
			return;

		var nonce = PairingCode.CreateNonce();
		var reply = CreateHeader(MessageType.PairNonce);
		reply.Nonce = Convert.ToHexStringLower(nonce);
		await FrameCodec.WriteHeaderAsync(stream, reply, cancellationToken).ConfigureAwait(false);

		FrameHeader reveal;
		using (var revealCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
		{
			revealCts.CancelAfter(TimeSpan.FromSeconds(30));
			reveal = await FrameCodec.ReadHeaderAsync(stream, MessageType.PairNonce, revealCts.Token).ConfigureAwait(false);
		}

		if (!TryParseNonce(reveal.Nonce, out var initiatorNonce) || !PairingCode.MatchesCommitment(initiatorNonce, request.Commitment))
			return;

		var code = PairingCode.Compute(channel.RemoteFingerprint, channel.LocalFingerprint, initiatorNonce, nonce);
		var pairingRequest = new PairingRequest(request.SenderId, request.SenderName ?? string.Empty, request.SenderMachine ?? string.Empty, remoteAddress, code);

		var accepted = false;
		var handler = PairingRequestHandler;
		if (handler is not null)
		{
			using var decisionCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			decisionCts.CancelAfter(OfferTimeout);
			try
			{
				accepted = await handler(pairingRequest, decisionCts.Token).ConfigureAwait(false);
			}
			catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
			{
				accepted = false;
			}
		}

		var confirmed = false;
		if (accepted)
		{
			using var confirmCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			confirmCts.CancelAfter(OfferTimeout);
			var confirm = await FrameCodec.ReadHeaderAsync(stream, MessageType.PairConfirm, confirmCts.Token).ConfigureAwait(false);
			confirmed = confirm.Accepted;
		}

		var result = CreateHeader(MessageType.PairResult);
		result.Accepted = accepted && confirmed;
		await FrameCodec.WriteHeaderAsync(stream, result, cancellationToken).ConfigureAwait(false);

		if (!accepted)
		{
			// Let the initiator send its confirmation before closing, so it reads the refusal instead of a reset
			try
			{
				using var drainCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
				drainCts.CancelAfter(TimeSpan.FromSeconds(5));
				await FrameCodec.ReadHeaderAsync(stream, MessageType.PairConfirm, drainCts.Token).ConfigureAwait(false);
			}
			catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException)
			{
			}
		}

		if (result.Accepted)
		{
			var trusted = new TrustedPeer(request.SenderId, channel.RemoteFingerprint, pairingRequest.SenderName, pairingRequest.SenderMachine, DateTimeOffset.Now);
			_trustStore.Trust(trusted);
			PeerPaired?.Invoke(this, trusted);
		}
	}

	private bool HandleChat(FrameHeader header, IPAddress remoteAddress)
	{
		if (string.IsNullOrWhiteSpace(header.Text) || header.Text.Length > MaxChatLength)
			return false;

		ChatReceived?.Invoke(this, new ChatMessage(
			header.SenderId,
			header.SenderName ?? string.Empty,
			header.SenderMachine ?? string.Empty,
			remoteAddress,
			header.Text,
			DateTimeOffset.Now));

		return true;
	}

	private async Task ReceiveTransferAsync(Stream stream, FrameHeader offer, IPAddress remoteAddress, CancellationToken cancellationToken)
	{
		var transferId = offer.TransferId;
		var files = offer.Files ?? [];

		var reply = CreateHeader(MessageType.TransferReply);
		reply.TransferId = transferId;

		if (files.Count is 0 or > MaxFilesPerTransfer ||
			files.Any(f => f.Length < 0 || !TransferPaths.IsSafeRelativePath(f.RelativePath)) ||
			files.Select(f => f.RelativePath).Distinct(StringComparer.OrdinalIgnoreCase).Count() != files.Count)
		{
			reply.Text = "Invalid transfer offer.";
			await FrameCodec.WriteHeaderAsync(stream, reply, cancellationToken).ConfigureAwait(false);
			return;
		}

		var request = new TransferRequest(transferId, offer.SenderId, offer.SenderName ?? string.Empty, offer.SenderMachine ?? string.Empty, remoteAddress, files);

		string? destination = null;
		var handler = TransferRequestHandler;
		if (handler is not null)
		{
			using var decisionCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			decisionCts.CancelAfter(OfferTimeout);
			try
			{
				destination = await handler(request, decisionCts.Token).ConfigureAwait(false);
			}
			catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
			{
				destination = null;
			}
		}

		if (string.IsNullOrEmpty(destination))
		{
			reply.Text = "Transfer declined.";
			await FrameCodec.WriteHeaderAsync(stream, reply, cancellationToken).ConfigureAwait(false);
			TransferReceived?.Invoke(this, new TransferResult(transferId, TransferStatus.Rejected, []));
			return;
		}

		Directory.CreateDirectory(destination);
		reply.Accepted = true;
		await FrameCodec.WriteHeaderAsync(stream, reply, cancellationToken).ConfigureAwait(false);

		var expected = files.ToDictionary(f => f.RelativePath, f => f.Length, StringComparer.OrdinalIgnoreCase);
		var total = files.Sum(f => f.Length);
		long transferred = 0;
		var buffer = new byte[NetworkDefaults.BufferSize];
		var saved = new List<string>();
		string? partialPath = null;

		try
		{
			while (true)
			{
				var header = await FrameCodec.ReadHeaderAsync(stream, cancellationToken).ConfigureAwait(false);
				if (header.Type == MessageType.TransferEnd)
					break;

				if (header.Type != MessageType.FileStart ||
					header.RelativePath is null ||
					!expected.Remove(header.RelativePath, out var announcedLength) ||
					header.Length != announcedLength)
				{
					throw new InvalidDataException("Unexpected file in transfer.");
				}

				var targetPath = TransferPaths.Resolve(destination, header.RelativePath);
				Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
				partialPath = targetPath + PartialExtension;

				using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
				await using (var target = new FileStream(partialPath, FileMode.Create, FileAccess.Write, FileShare.None, NetworkDefaults.BufferSize, FileOptions.Asynchronous))
				{
					var remaining = header.Length;
					while (remaining > 0)
					{
						var read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), cancellationToken).ConfigureAwait(false);
						if (read == 0)
							throw new EndOfStreamException("Connection closed during transfer.");

						hash.AppendData(buffer, 0, read);
						await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
						remaining -= read;
						transferred += read;
						ReceiveProgress?.Invoke(this, new TransferProgress(transferId, header.RelativePath, transferred, total));
					}
				}

				var end = await FrameCodec.ReadHeaderAsync(stream, MessageType.FileEnd, cancellationToken).ConfigureAwait(false);
				if (!string.Equals(end.Sha256, Convert.ToHexStringLower(hash.GetHashAndReset()), StringComparison.Ordinal))
					throw new InvalidDataException($"Checksum mismatch for {header.RelativePath}.");

				var finalPath = TransferPaths.GetAvailablePath(targetPath);
				File.Move(partialPath, finalPath);
				partialPath = null;
				saved.Add(finalPath);
			}

			if (expected.Count != 0)
				throw new InvalidDataException("Transfer ended before every file was received.");

			var confirmation = CreateHeader(MessageType.TransferEnd);
			confirmation.TransferId = transferId;
			confirmation.Accepted = true;
			await FrameCodec.WriteHeaderAsync(stream, confirmation, cancellationToken).ConfigureAwait(false);

			TransferReceived?.Invoke(this, new TransferResult(transferId, TransferStatus.Completed, saved));
		}
		catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException or UnauthorizedAccessException)
		{
			if (partialPath is not null)
				TryDelete(partialPath);

			var status = ex is OperationCanceledException ? TransferStatus.Cancelled : TransferStatus.Failed;
			TransferReceived?.Invoke(this, new TransferResult(transferId, status, saved, ex.Message));

			if (ex is InvalidDataException)
				await TrySendFailureAsync(stream, transferId, ex.Message).ConfigureAwait(false);
		}
	}

	private async Task TrySendFailureAsync(Stream stream, Guid transferId, string reason)
	{
		try
		{
			var failure = CreateHeader(MessageType.TransferEnd);
			failure.TransferId = transferId;
			failure.Text = reason;
			using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
			await FrameCodec.WriteHeaderAsync(stream, failure, cts.Token).ConfigureAwait(false);
		}
		catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
		{
		}
	}

	private static void TryDelete(string path)
	{
		try
		{
			File.Delete(path);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
	}
}
