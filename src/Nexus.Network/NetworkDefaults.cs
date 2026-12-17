// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Network;

/// <summary>
/// Default ports and timings of the NEXUS LAN protocol.
/// </summary>
public static class NetworkDefaults
{
	public const int ProtocolVersion = 1;

	/// <summary>UDP port used to announce and discover peers.</summary>
	public const int DiscoveryPort = 47800;

	/// <summary>TCP port used for chat messages and file transfers.</summary>
	public const int ServicePort = 47801;

	public static readonly TimeSpan BeaconInterval = TimeSpan.FromSeconds(3);

	/// <summary>A peer that sent no beacon for this long is considered gone.</summary>
	public static readonly TimeSpan PeerTimeout = TimeSpan.FromSeconds(10);

	/// <summary>Size of the buffer used to copy file content.</summary>
	public const int BufferSize = 81920;
}
