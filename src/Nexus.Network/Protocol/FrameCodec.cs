// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Buffers.Binary;
using System.Text.Json;

namespace Nexus.Network.Protocol;

/// <summary>
/// Reads and writes frame headers: a 4-byte big-endian length followed by the JSON header.
/// Raw file content, when any, follows the header and is <see cref="FrameHeader.Length"/> bytes long.
/// </summary>
public static class FrameCodec
{
	/// <summary>Largest accepted header, to protect against malformed or hostile input.</summary>
	public const int MaxHeaderLength = 1024 * 1024;

	public static async Task WriteHeaderAsync(Stream stream, FrameHeader header, CancellationToken cancellationToken = default)
	{
		var json = JsonSerializer.SerializeToUtf8Bytes(header, ProtocolJsonContext.Default.FrameHeader);
		if (json.Length > MaxHeaderLength)
			throw new InvalidDataException("Frame header is too large.");

		var prefix = new byte[4];
		BinaryPrimitives.WriteInt32BigEndian(prefix, json.Length);

		await stream.WriteAsync(prefix, cancellationToken).ConfigureAwait(false);
		await stream.WriteAsync(json, cancellationToken).ConfigureAwait(false);
		await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
	}

	public static async Task<FrameHeader> ReadHeaderAsync(Stream stream, CancellationToken cancellationToken = default)
	{
		var prefix = new byte[4];
		await stream.ReadExactlyAsync(prefix, cancellationToken).ConfigureAwait(false);

		var length = BinaryPrimitives.ReadInt32BigEndian(prefix);
		if (length <= 0 || length > MaxHeaderLength)
			throw new InvalidDataException($"Invalid frame header length: {length}.");

		var json = new byte[length];
		await stream.ReadExactlyAsync(json, cancellationToken).ConfigureAwait(false);

		return JsonSerializer.Deserialize(json, ProtocolJsonContext.Default.FrameHeader)
			?? throw new InvalidDataException("Empty frame header.");
	}

	public static async Task<FrameHeader> ReadHeaderAsync(Stream stream, MessageType expected, CancellationToken cancellationToken = default)
	{
		var header = await ReadHeaderAsync(stream, cancellationToken).ConfigureAwait(false);
		if (header.Type != expected)
			throw new InvalidDataException($"Expected {expected} but received {header.Type}.");

		return header;
	}
}
