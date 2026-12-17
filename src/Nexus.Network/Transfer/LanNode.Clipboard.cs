// Copyright (c) NEXUS
// Licensed under the MIT License.

using Nexus.Network.Protocol;

namespace Nexus.Network.Transfer;

/// <summary>
/// Clipboard content sent to a peer: text, a PNG image, or both.
/// </summary>
public sealed record ClipboardContent(string? Text, byte[]? ImagePng)
{
	public bool IsEmpty
		=> string.IsNullOrEmpty(Text) && (ImagePng is null || ImagePng.Length == 0);
}

public sealed record ClipboardMessage(Guid SenderId, string SenderName, string SenderMachine, IPAddress SenderAddress, ClipboardContent Content, DateTimeOffset ReceivedAt);

public sealed partial class LanNode
{
	/// <summary>Longest clipboard text accepted, in characters.</summary>
	public const int MaxClipboardText = 256 * 1024;

	/// <summary>Largest clipboard image accepted, in bytes.</summary>
	public const int MaxClipboardImage = 32 * 1024 * 1024;

	private const string PngContentType = "image/png";

	/// <summary>Raised when a paired peer sends its clipboard.</summary>
	public event EventHandler<ClipboardMessage>? ClipboardReceived;

	/// <summary>Sends text or an image to a peer's clipboard.</summary>
	/// <exception cref="PeerNotPairedException">The peer is not paired, or its certificate changed.</exception>
	public async Task SendClipboardAsync(PeerInfo peer, ClipboardContent content, CancellationToken cancellationToken = default)
	{
		if (content.IsEmpty)
			throw new ArgumentException("Nothing to send.", nameof(content));
		if (content.Text?.Length > MaxClipboardText)
			throw new ArgumentException($"Text longer than {MaxClipboardText} characters.", nameof(content));
		if (content.ImagePng?.Length > MaxClipboardImage)
			throw new ArgumentException($"Image larger than {MaxClipboardImage} bytes.", nameof(content));

		using var client = new TcpClient();
		await using var channel = await ConnectAsync(client, peer, true, cancellationToken).ConfigureAwait(false);

		var header = CreateHeader(MessageType.ClipboardPush);
		header.Text = content.Text;
		if (content.ImagePng is { Length: > 0 } image)
		{
			header.ContentType = PngContentType;
			header.Length = image.Length;
		}

		await FrameCodec.WriteHeaderAsync(channel.Stream, header, cancellationToken).ConfigureAwait(false);
		if (content.ImagePng is { Length: > 0 } bytes)
		{
			await channel.Stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
			await channel.Stream.FlushAsync(cancellationToken).ConfigureAwait(false);
		}

		using var ackCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		ackCts.CancelAfter(TimeSpan.FromSeconds(30));
		var ack = await FrameCodec.ReadHeaderAsync(channel.Stream, MessageType.ClipboardAck, ackCts.Token).ConfigureAwait(false);
		if (!ack.Accepted)
			throw new IOException(ack.Text ?? "Clipboard refused.");
	}

	private async Task HandleClipboardAsync(Stream stream, FrameHeader header, IPAddress remoteAddress, CancellationToken cancellationToken)
	{
		var ack = CreateHeader(MessageType.ClipboardAck);
		byte[]? image = null;

		if (header.ContentType is not null)
		{
			if (header.ContentType != PngContentType || header.Length <= 0 || header.Length > MaxClipboardImage)
			{
				ack.Text = "Unsupported clipboard content.";
				await FrameCodec.WriteHeaderAsync(stream, ack, cancellationToken).ConfigureAwait(false);
				return;
			}

			image = new byte[header.Length];
			using var readCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			readCts.CancelAfter(TimeSpan.FromMinutes(2));
			await stream.ReadExactlyAsync(image, readCts.Token).ConfigureAwait(false);
		}

		var content = new ClipboardContent(header.Text, image);
		if (content.IsEmpty || header.Text?.Length > MaxClipboardText)
		{
			ack.Text = "Invalid clipboard content.";
			await FrameCodec.WriteHeaderAsync(stream, ack, cancellationToken).ConfigureAwait(false);
			return;
		}

		var handler = ClipboardReceived;
		ack.Accepted = handler is not null;
		if (handler is null)
			ack.Text = "Clipboard sharing is off.";

		await FrameCodec.WriteHeaderAsync(stream, ack, cancellationToken).ConfigureAwait(false);
		handler?.Invoke(this, new ClipboardMessage(
			header.SenderId,
			header.SenderName ?? string.Empty,
			header.SenderMachine ?? string.Empty,
			remoteAddress,
			content,
			DateTimeOffset.Now));
	}
}
