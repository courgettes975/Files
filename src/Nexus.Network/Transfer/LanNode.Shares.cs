// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Security.Cryptography;
using Nexus.Network.Protocol;
using Nexus.Network.Shares;

namespace Nexus.Network.Transfer;

public sealed partial class LanNode
{
	/// <summary>Entries sent per frame of a listing, to stay well below the header size limit.</summary>
	private const int EntriesPerFrame = 1000;

	/// <summary>Gives the folders this computer shares. Without it, nothing is shared.</summary>
	public IShareProvider? ShareProvider { get; set; }

	/// <summary>Raised when a peer downloads a file from a shared folder.</summary>
	public event EventHandler<(Guid PeerId, string Path)>? ShareFileServed;

	/// <summary>Lists the folders a paired peer shares with this computer.</summary>
	public async Task<IReadOnlyList<ShareInfo>> ListSharesAsync(PeerInfo peer, CancellationToken cancellationToken = default)
	{
		using var client = new TcpClient();
		await using var channel = await ConnectAsync(client, peer, true, cancellationToken).ConfigureAwait(false);

		await FrameCodec.WriteHeaderAsync(channel.Stream, CreateHeader(MessageType.ShareList), cancellationToken).ConfigureAwait(false);
		var reply = await ReadShareReplyAsync(channel.Stream, MessageType.ShareListReply, cancellationToken).ConfigureAwait(false);
		return reply.Shares ?? [];
	}

	/// <summary>
	/// Lists a folder of a peer's share: its direct children, or every file below it when <paramref name="recursive"/> is true.
	/// </summary>
	/// <param name="relativePath">Folder inside the share, with '/' separators; empty for the root.</param>
	public async Task<IReadOnlyList<ShareEntry>> BrowseShareAsync(PeerInfo peer, Guid shareId, string relativePath, bool recursive, CancellationToken cancellationToken = default)
	{
		using var client = new TcpClient();
		await using var channel = await ConnectAsync(client, peer, true, cancellationToken).ConfigureAwait(false);

		var request = CreateHeader(MessageType.ShareBrowse);
		request.ShareId = shareId;
		request.RelativePath = relativePath;
		request.Recursive = recursive;
		await FrameCodec.WriteHeaderAsync(channel.Stream, request, cancellationToken).ConfigureAwait(false);

		var entries = new List<ShareEntry>();
		while (true)
		{
			var frame = await ReadShareReplyAsync(channel.Stream, MessageType.ShareEntries, cancellationToken).ConfigureAwait(false);
			foreach (var entry in frame.Entries ?? [])
			{
				// A listing must stay inside the folder asked for
				if (TransferPaths.IsSafeRelativePath(entry.RelativePath) && entry.Length >= 0)
					entries.Add(entry);
			}

			if (frame.Done)
				return entries;
		}
	}

	/// <summary>
	/// Downloads a file of a peer's share to <paramref name="targetPath"/>, replacing it, and gives it the remote last write time.
	/// The content is checked with SHA-256 before it replaces anything.
	/// </summary>
	public async Task DownloadShareFileAsync(PeerInfo peer, Guid shareId, string relativePath, string targetPath, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
	{
		if (!TransferPaths.IsSafeRelativePath(relativePath))
			throw new ArgumentException("Invalid path.", nameof(relativePath));

		using var client = new TcpClient();
		await using var channel = await ConnectAsync(client, peer, true, cancellationToken).ConfigureAwait(false);
		var stream = channel.Stream;

		var request = CreateHeader(MessageType.ShareFileRequest);
		request.ShareId = shareId;
		request.RelativePath = relativePath;
		await FrameCodec.WriteHeaderAsync(stream, request, cancellationToken).ConfigureAwait(false);

		var start = await ReadShareReplyAsync(stream, MessageType.FileStart, cancellationToken).ConfigureAwait(false);
		if (start.Length < 0)
			throw new InvalidDataException("Invalid file length.");

		Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(targetPath))!);
		var partialPath = targetPath + ShareAccess.PartialExtension;
		try
		{
			using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
			var buffer = new byte[NetworkDefaults.BufferSize];
			await using (var target = new FileStream(partialPath, FileMode.Create, FileAccess.Write, FileShare.None, NetworkDefaults.BufferSize, FileOptions.Asynchronous))
			{
				var remaining = start.Length;
				long received = 0;
				while (remaining > 0)
				{
					var read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), cancellationToken).ConfigureAwait(false);
					if (read == 0)
						throw new EndOfStreamException("Connection closed during download.");

					hash.AppendData(buffer, 0, read);
					await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
					remaining -= read;
					received += read;
					progress?.Report(received);
				}
			}

			var end = await FrameCodec.ReadHeaderAsync(stream, MessageType.FileEnd, cancellationToken).ConfigureAwait(false);
			if (!string.Equals(end.Sha256, Convert.ToHexStringLower(hash.GetHashAndReset()), StringComparison.Ordinal))
				throw new InvalidDataException($"Checksum mismatch for {relativePath}.");

			File.Move(partialPath, targetPath, true);
			File.SetLastWriteTimeUtc(targetPath, ShareAccess.FromUnix(start.Modified));
		}
		catch
		{
			TryDelete(partialPath);
			throw;
		}
	}

	private static async Task<FrameHeader> ReadShareReplyAsync(Stream stream, MessageType expected, CancellationToken cancellationToken)
	{
		using var replyCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		replyCts.CancelAfter(TimeSpan.FromMinutes(2));
		var reply = await FrameCodec.ReadHeaderAsync(stream, replyCts.Token).ConfigureAwait(false);

		// A refusal comes back as the expected type with an error text and Accepted left false
		if (!reply.Accepted)
			throw new ShareRequestException(reply.Text ?? "Request refused.");

		if (reply.Type != expected)
			throw new InvalidDataException($"Expected {expected} but received {reply.Type}.");

		return reply;
	}

	private async Task HandleShareRequestAsync(Stream stream, FrameHeader request, CancellationToken cancellationToken)
	{
		var shares = ShareProvider?.GetShares(request.SenderId) ?? [];
		shares = shares.Where(s => s.IsAllowed(request.SenderId)).ToList();

		if (request.Type == MessageType.ShareList)
		{
			var reply = CreateHeader(MessageType.ShareListReply);
			reply.Accepted = true;
			reply.Shares = shares.Select(s => new ShareInfo { Id = s.Id, Name = s.Name }).ToList();
			await FrameCodec.WriteHeaderAsync(stream, reply, cancellationToken).ConfigureAwait(false);
			return;
		}

		var replyType = request.Type == MessageType.ShareBrowse ? MessageType.ShareEntries : MessageType.FileStart;
		var share = shares.FirstOrDefault(s => s.Id == request.ShareId);
		var path = share is null || !Directory.Exists(share.Path) ? null : ShareAccess.Resolve(share.Path, request.RelativePath);
		if (share is null || path is null)
		{
			await SendShareRefusalAsync(stream, replyType, "Shared folder or item not found.", cancellationToken).ConfigureAwait(false);
			return;
		}

		if (request.Type == MessageType.ShareBrowse)
		{
			if (!Directory.Exists(path))
			{
				await SendShareRefusalAsync(stream, replyType, "Folder not found.", cancellationToken).ConfigureAwait(false);
				return;
			}

			var batch = new List<ShareEntry>(EntriesPerFrame);
			foreach (var entry in ShareAccess.List(path, request.Recursive))
			{
				batch.Add(entry);
				if (batch.Count == EntriesPerFrame)
				{
					await SendEntriesAsync(stream, batch, false, cancellationToken).ConfigureAwait(false);
					batch = new List<ShareEntry>(EntriesPerFrame);
				}
			}

			await SendEntriesAsync(stream, batch, true, cancellationToken).ConfigureAwait(false);
			return;
		}

		var file = new FileInfo(path);
		if (!file.Exists || file.Name.EndsWith(ShareAccess.PartialExtension, StringComparison.OrdinalIgnoreCase))
		{
			await SendShareRefusalAsync(stream, replyType, "File not found.", cancellationToken).ConfigureAwait(false);
			return;
		}

		FileStream source;
		try
		{
			source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, NetworkDefaults.BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			await SendShareRefusalAsync(stream, replyType, "File cannot be read: " + ex.Message, cancellationToken).ConfigureAwait(false);
			return;
		}

		await using (source)
		{
			// Send the length known now, even if the file grows meanwhile
			var length = source.Length;
			var start = CreateHeader(MessageType.FileStart);
			start.Accepted = true;
			start.RelativePath = request.RelativePath;
			start.Length = length;
			start.Modified = ShareAccess.ToUnix(file.LastWriteTimeUtc);
			await FrameCodec.WriteHeaderAsync(stream, start, cancellationToken).ConfigureAwait(false);

			using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
			var buffer = new byte[NetworkDefaults.BufferSize];
			var remaining = length;
			while (remaining > 0)
			{
				var read = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), cancellationToken).ConfigureAwait(false);
				if (read == 0)
					throw new IOException($"File shrank while being sent: {path}");

				hash.AppendData(buffer, 0, read);
				await stream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
				remaining -= read;
			}

			var end = CreateHeader(MessageType.FileEnd);
			end.Sha256 = Convert.ToHexStringLower(hash.GetHashAndReset());
			await FrameCodec.WriteHeaderAsync(stream, end, cancellationToken).ConfigureAwait(false);
		}

		ShareFileServed?.Invoke(this, (request.SenderId, path));
	}

	private async Task SendEntriesAsync(Stream stream, List<ShareEntry> entries, bool done, CancellationToken cancellationToken)
	{
		var frame = CreateHeader(MessageType.ShareEntries);
		frame.Accepted = true;
		frame.Entries = entries;
		frame.Done = done;
		await FrameCodec.WriteHeaderAsync(stream, frame, cancellationToken).ConfigureAwait(false);
	}

	private async Task SendShareRefusalAsync(Stream stream, MessageType type, string reason, CancellationToken cancellationToken)
	{
		var refusal = CreateHeader(type);
		refusal.Text = reason;
		await FrameCodec.WriteHeaderAsync(stream, refusal, cancellationToken).ConfigureAwait(false);
	}
}
