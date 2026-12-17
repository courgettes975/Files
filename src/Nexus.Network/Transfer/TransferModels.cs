// Copyright (c) NEXUS
// Licensed under the MIT License.

using Nexus.Network.Protocol;

namespace Nexus.Network.Transfer;

/// <summary>
/// A chat message received from a peer.
/// </summary>
public sealed record ChatMessage(Guid SenderId, string SenderName, string SenderMachine, IPAddress SenderAddress, string Text, DateTimeOffset ReceivedAt);

/// <summary>
/// A transfer offer waiting for the user's answer.
/// </summary>
public sealed record TransferRequest(Guid TransferId, Guid SenderId, string SenderName, string SenderMachine, IPAddress SenderAddress, IReadOnlyList<TransferFileInfo> Files)
{
	public long TotalLength
		=> Files.Sum(f => f.Length);
}

/// <summary>
/// Progress of a transfer, in bytes.
/// </summary>
public readonly record struct TransferProgress(Guid TransferId, string CurrentFile, long TransferredBytes, long TotalBytes);

public enum TransferStatus
{
	Completed,
	Rejected,
	Cancelled,
	Failed,
}

/// <summary>
/// Outcome of a transfer, on the sending or the receiving side.
/// </summary>
public sealed record TransferResult(Guid TransferId, TransferStatus Status, IReadOnlyList<string> Files, string? Error = null);

/// <summary>
/// Decides where an incoming transfer is saved.
/// Returns the destination folder, or null to reject the transfer.
/// </summary>
public delegate Task<string?> TransferRequestHandler(TransferRequest request, CancellationToken cancellationToken);

/// <summary>
/// A pairing asked by a peer. Show <see cref="Code"/> to the local user: the other user types it.
/// </summary>
public sealed record PairingRequest(Guid SenderId, string SenderName, string SenderMachine, IPAddress SenderAddress, string Code);

/// <summary>
/// Asks the local user to accept a pairing. Returns true to accept.
/// </summary>
public delegate Task<bool> PairingRequestHandler(PairingRequest request, CancellationToken cancellationToken);

public enum PairingResult
{
	Paired,
	Rejected,
	WrongCode,
	Cancelled,
	Failed,
}

/// <summary>
/// The peer is not paired, or presented another certificate than the one paired.
/// </summary>
public sealed class PeerNotPairedException(PeerInfo peer) : IOException($"{peer.DisplayName} ({peer.MachineName}) is not paired with this computer.")
{
	public PeerInfo Peer { get; } = peer;
}
