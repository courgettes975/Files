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
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(DiscoveryBeacon))]
[JsonSerializable(typeof(FrameHeader))]
internal sealed partial class ProtocolJsonContext : JsonSerializerContext
{
}
