// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Network;

/// <summary>
/// Another NEXUS instance found on the local network.
/// </summary>
public sealed record PeerInfo(Guid Id, string DisplayName, string MachineName, IPAddress Address, int Port, DateTimeOffset LastSeen)
{
	public IPEndPoint EndPoint
		=> new(Address, Port);
}
