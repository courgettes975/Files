// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Network.Shares;

/// <summary>
/// A local folder offered to paired peers, read only.
/// </summary>
/// <param name="AllowedPeers">Peers allowed to see it; empty for every paired peer.</param>
public sealed record SharedFolder(Guid Id, string Name, string Path, IReadOnlyList<Guid> AllowedPeers)
{
	public bool IsAllowed(Guid peerId)
		=> AllowedPeers.Count == 0 || AllowedPeers.Contains(peerId);
}

/// <summary>
/// Gives the folders shared with a peer.
/// </summary>
public interface IShareProvider
{
	IReadOnlyList<SharedFolder> GetShares(Guid peerId);
}

/// <summary>
/// Thrown when a peer refuses a share request: unknown share, missing item or access denied.
/// </summary>
public sealed class ShareRequestException(string message) : IOException(message)
{
}
