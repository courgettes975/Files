// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Text.Json.Serialization;

namespace Nexus.Network.Protocol;

public enum MessageType
{
	Chat = 1,
	TransferOffer = 2,
	TransferReply = 3,
	FileStart = 4,
	FileEnd = 5,
	TransferEnd = 6,
	PairRequest = 7,
	PairNonce = 8,
	PairConfirm = 9,
	PairResult = 10,
	ChatAck = 11,
	ShareList = 12,
	ShareListReply = 13,
	ShareBrowse = 14,
	ShareEntries = 15,
	ShareFileRequest = 16,
	ClipboardPush = 17,
	ClipboardAck = 18,
}

/// <summary>
/// UDP announcement sent periodically by every instance.
/// </summary>
public sealed class DiscoveryBeacon
{
	public int Version { get; set; }

	public Guid Id { get; set; }

	public string DisplayName { get; set; } = string.Empty;

	public string MachineName { get; set; } = string.Empty;

	public int Port { get; set; }
}

/// <summary>
/// A file announced in a transfer offer.
/// </summary>
public sealed class TransferFileInfo
{
	/// <summary>Path relative to the transfer root, with '/' separators.</summary>
	public string RelativePath { get; set; } = string.Empty;

	public long Length { get; set; }
}

/// <summary>
/// A folder a peer shares on the local network.
/// </summary>
public sealed class ShareInfo
{
	public Guid Id { get; set; }

	public string Name { get; set; } = string.Empty;
}

/// <summary>
/// A file or folder inside a shared folder.
/// </summary>
public sealed class ShareEntry
{
	/// <summary>Path relative to the browsed folder, with '/' separators.</summary>
	public string RelativePath { get; set; } = string.Empty;

	public bool IsFolder { get; set; }

	public long Length { get; set; }

	/// <summary>Last write time, in Unix milliseconds (UTC).</summary>
	public long Modified { get; set; }
}

/// <summary>
/// Header of a TCP frame. Only the fields used by <see cref="Type"/> are set.
/// </summary>
public sealed class FrameHeader
{
	public MessageType Type { get; set; }

	public int Version { get; set; } = NetworkDefaults.ProtocolVersion;

	public Guid SenderId { get; set; }

	public string? SenderName { get; set; }

	public string? SenderMachine { get; set; }

	public string? Text { get; set; }

	public Guid TransferId { get; set; }

	public List<TransferFileInfo>? Files { get; set; }

	public bool Accepted { get; set; }

	public string? RelativePath { get; set; }

	public long Length { get; set; }

	/// <summary>Lowercase hexadecimal SHA-256 of the file content.</summary>
	public string? Sha256 { get; set; }

	/// <summary>Pairing: hash of the initiator's nonce, sent before the nonce itself.</summary>
	public string? Commitment { get; set; }

	/// <summary>Pairing: random nonce, hexadecimal.</summary>
	public string? Nonce { get; set; }

	/// <summary>Shares: the shared folder addressed.</summary>
	public Guid ShareId { get; set; }

	/// <summary>Shares: list every file below the folder instead of its direct children.</summary>
	public bool Recursive { get; set; }

	/// <summary>Shares: last frame of a listing.</summary>
	public bool Done { get; set; }

	/// <summary>Shares: last write time of a file, in Unix milliseconds (UTC).</summary>
	public long Modified { get; set; }

	public List<ShareInfo>? Shares { get; set; }

	public List<ShareEntry>? Entries { get; set; }

	/// <summary>Clipboard: format of the bytes that follow the header ("image/png"), or null for text only.</summary>
	public string? ContentType { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(DiscoveryBeacon))]
[JsonSerializable(typeof(FrameHeader))]
internal sealed partial class ProtocolJsonContext : JsonSerializerContext
{
}
