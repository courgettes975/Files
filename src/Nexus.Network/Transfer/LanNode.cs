// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Security.Cryptography;
using Nexus.Network.Protocol;

namespace Nexus.Network.Transfer;

/// <summary>
/// Receives chat messages and files from peers, and sends them.
/// One TCP connection carries one chat message or one transfer.
/// </summary>
public sealed class LanNode : IAsyncDisposable
{
	/// <summary>Longest chat message accepted, in characters.</summary>
	public const int MaxChatLength = 16 * 1024;

	/// <summary>Most files accepted in one transfer.</summary>
	public const int MaxFilesPerTransfer = 100_000;

	private const string PartialExtension = ".nexuspart";

	private readonly LocalIdentity _identity;
	private readonly IConnectionSecurity _security;
	private readonly int _port;

	private CancellationTokenSource? _cts;
	private TcpListener? _listener;
	private Task? _acceptLoop;

	public LanNode(LocalIdentity identity, int port = NetworkDefaults.ServicePort, IConnectionSecurity? security = null)
	{
		_identity = identity;
		_port = port;
		_security = security ?? PlainConnectionSecurity.Instance;
	}

	/// <summary>Raised when a chat message arrives.</summary>
	public event EventHandler<ChatMessage>? ChatReceived;

	/// <summary>Raised while files are received.</summary>
	public event EventHandler<TransferProgress>? ReceiveProgress;

	/// <summary>Raised when an incoming transfer ends, whatever its outcome.</summary>
	public event EventHandler<TransferResult>? TransferReceived;

	/// <summary>Decides whether and where incoming files are saved. Without it, every transfer is rejected.</summary>
	public TransferRequestHandler? TransferRequestHandler { get; set; }

	/// <summary>How long a sender waits for the receiving user to accept a transfer.</summary>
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
	public async Task SendChatAsync(IPEndPoint peer, string text, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(text);
		if (text.Length > MaxChatLength)
			throw new ArgumentException($"Message longer than {MaxChatLength} characters.", nameof(text));

		using var client = new TcpClient();
		await client.ConnectAsync(peer, cancellationToken).ConfigureAwait(false);
		await using var stream = await _security.SecureClientStreamAsync(client.GetStream(), peer, cancellationToken).ConfigureAwait(false);

		var header = CreateHeader(MessageType.Chat);
		header.Text = text;
		await FrameCodec.WriteHeaderAsync(stream, header, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>Sends files and folders to a peer, once its user accepts them.</summary>
	public async Task<TransferResult> SendFilesAsync(IPEndPoint peer, IEnumerable<string> paths, IProgress<TransferProgress>? progress = null, CancellationToken cancellationToken = default)
	{
		var files = TransferPaths.Expand(paths);
		var transferId = Guid.NewGuid();
		var sent = new List<string>();

		try
		{
			using var client = new TcpClient();
			await client.ConnectAsync(peer, cancellationToken).ConfigureAwait(false);
			await using var stream = await _security.SecureClientStreamAsync(client.GetStream(), peer, cancellationToken).ConfigureAwait(false);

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
		catch (Exception ex) when (ex is IOException or SocketException or InvalidDataException or OperationCanceledException)
		{
			return new TransferResult(transferId, TransferStatus.Failed, sent, ex.Message);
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

			_ = HandleConnectionAsync(client, cancellationToken);
		}
	}

	private async Task HandleConnectionAsync(TcpClient client, CancellationToken cancellationToken)
	{
		using var _ = client;
		var remoteAddress = (client.Client.RemoteEndPoint as IPEndPoint)?.Address ?? IPAddress.None;

		try
		{
			await using var stream = await _security.SecureServerStreamAsync(client.GetStream(), remoteAddress, cancellationToken).ConfigureAwait(false);

			FrameHeader header;
			using (var firstFrameCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
			{
				firstFrameCts.CancelAfter(TimeSpan.FromSeconds(30));
				header = await FrameCodec.ReadHeaderAsync(stream, firstFrameCts.Token).ConfigureAwait(false);
			}

			if (header.Version != NetworkDefaults.ProtocolVersion || header.SenderId == Guid.Empty)
				return;

			switch (header.Type)
			{
				case MessageType.Chat:
					HandleChat(header, remoteAddress);
					break;
				case MessageType.TransferOffer:
					await ReceiveTransferAsync(stream, header, remoteAddress, cancellationToken).ConfigureAwait(false);
					break;
			}
		}
		catch (Exception ex) when (ex is IOException or SocketException or InvalidDataException or OperationCanceledException or System.Text.Json.JsonException or System.Security.Authentication.AuthenticationException)
		{
			// A broken or hostile connection must not stop the node
		}
	}

	private void HandleChat(FrameHeader header, IPAddress remoteAddress)
	{
		if (string.IsNullOrWhiteSpace(header.Text) || header.Text.Length > MaxChatLength)
			return;

		ChatReceived?.Invoke(this, new ChatMessage(
			header.SenderId,
			header.SenderName ?? string.Empty,
			header.SenderMachine ?? string.Empty,
			remoteAddress,
			header.Text,
			DateTimeOffset.Now));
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
