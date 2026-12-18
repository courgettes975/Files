// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Collections.Concurrent;
using System.Text.Json;
using Nexus.Network.Protocol;

namespace Nexus.Network.Discovery;

/// <summary>
/// Announces this instance by UDP broadcast and keeps the list of peers seen on the local network.
/// </summary>
public sealed class PeerDiscovery : IAsyncDisposable
{
	/// <summary>Most peers kept; beacons of further unknown peers are ignored, so a flood cannot fill memory.</summary>
	public const int MaxPeers = 256;

	/// <summary>Longest display or machine name kept from a beacon.</summary>
	public const int MaxNameLength = 64;

	private readonly LocalIdentity _identity;
	private readonly int _servicePort;
	private readonly int _discoveryPort;
	private readonly IPAddress _broadcastAddress;
	private readonly TimeProvider _timeProvider;
	private readonly ConcurrentDictionary<Guid, PeerInfo> _peers = new();

	private CancellationTokenSource? _cts;
	private UdpClient? _udp;
	private Task? _receiveLoop;
	private Task? _announceLoop;

	public PeerDiscovery(LocalIdentity identity, int servicePort = NetworkDefaults.ServicePort, int discoveryPort = NetworkDefaults.DiscoveryPort, IPAddress? broadcastAddress = null, TimeProvider? timeProvider = null)
	{
		_identity = identity;
		_servicePort = servicePort;
		_discoveryPort = discoveryPort;
		_broadcastAddress = broadcastAddress ?? IPAddress.Broadcast;
		_timeProvider = timeProvider ?? TimeProvider.System;
	}

	/// <summary>Raised when a peer appears or changes its name, address or port.</summary>
	public event EventHandler<PeerInfo>? PeerFound;

	/// <summary>Raised when a peer stops announcing itself.</summary>
	public event EventHandler<PeerInfo>? PeerLost;

	public IReadOnlyCollection<PeerInfo> Peers
		=> _peers.Values.ToArray();

	public bool IsRunning
		=> _cts is not null;

	public void Start()
	{
		if (_cts is not null)
			return;

		_cts = new CancellationTokenSource();

		var udp = new UdpClient(AddressFamily.InterNetwork);
		udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
		udp.EnableBroadcast = true;
		udp.Client.Bind(new IPEndPoint(IPAddress.Any, _discoveryPort));
		_udp = udp;

		_receiveLoop = ReceiveLoopAsync(udp, _cts.Token);
		_announceLoop = AnnounceLoopAsync(udp, _cts.Token);
	}

	public async Task StopAsync()
	{
		if (_cts is null)
			return;

		await _cts.CancelAsync().ConfigureAwait(false);
		_udp?.Dispose();

		try
		{
			await Task.WhenAll(_receiveLoop ?? Task.CompletedTask, _announceLoop ?? Task.CompletedTask).ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
		}

		_cts.Dispose();
		_cts = null;
		_udp = null;
		_peers.Clear();
	}

	public ValueTask DisposeAsync()
		=> new(StopAsync());

	/// <summary>Encodes the beacon announcing this instance.</summary>
	public byte[] CreateBeacon()
	{
		var beacon = new DiscoveryBeacon
		{
			Version = NetworkDefaults.ProtocolVersion,
			Id = _identity.Id,
			DisplayName = _identity.DisplayName,
			MachineName = _identity.MachineName,
			Port = _servicePort,
		};

		return JsonSerializer.SerializeToUtf8Bytes(beacon, ProtocolJsonContext.Default.DiscoveryBeacon);
	}

	/// <summary>Records a received beacon. Returns the peer, or null if the beacon is ignored.</summary>
	public PeerInfo? HandleBeacon(ReadOnlySpan<byte> data, IPAddress sender)
	{
		DiscoveryBeacon? beacon;
		try
		{
			beacon = JsonSerializer.Deserialize(data, ProtocolJsonContext.Default.DiscoveryBeacon);
		}
		catch (JsonException)
		{
			return null;
		}

		if (beacon is null ||
			beacon.Version != NetworkDefaults.ProtocolVersion ||
			beacon.Id == Guid.Empty ||
			beacon.Id == _identity.Id ||
			beacon.Port is <= 0 or > IPEndPoint.MaxPort ||
			(_peers.Count >= MaxPeers && !_peers.ContainsKey(beacon.Id)))
		{
			return null;
		}

		var peer = new PeerInfo(beacon.Id, CleanName(beacon.DisplayName), CleanName(beacon.MachineName), sender, beacon.Port, _timeProvider.GetUtcNow());
		var isNew = true;
		_peers.AddOrUpdate(peer.Id, peer, (_, previous) =>
		{
			isNew = previous.Address.Equals(peer.Address) is false ||
				previous.Port != peer.Port ||
				previous.DisplayName != peer.DisplayName ||
				previous.MachineName != peer.MachineName;

			return peer;
		});

		if (isNew)
			PeerFound?.Invoke(this, peer);

		return peer;
	}

	private static string CleanName(string? name)
	{
		if (string.IsNullOrWhiteSpace(name))
			return "?";

		var clean = new string(name.Where(c => !char.IsControl(c)).Take(MaxNameLength).ToArray()).Trim();
		return clean.Length == 0 ? "?" : clean;
	}

	/// <summary>Removes the peers whose last beacon is older than <see cref="NetworkDefaults.PeerTimeout"/>.</summary>
	public void PruneExpiredPeers()
	{
		var limit = _timeProvider.GetUtcNow() - NetworkDefaults.PeerTimeout;
		foreach (var peer in _peers.Values)
		{
			if (peer.LastSeen < limit && _peers.TryRemove(new KeyValuePair<Guid, PeerInfo>(peer.Id, peer)))
				PeerLost?.Invoke(this, peer);
		}
	}

	private async Task ReceiveLoopAsync(UdpClient udp, CancellationToken cancellationToken)
	{
		while (!cancellationToken.IsCancellationRequested)
		{
			UdpReceiveResult result;
			try
			{
				result = await udp.ReceiveAsync(cancellationToken).ConfigureAwait(false);
			}
			catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
			{
				return;
			}
			catch (SocketException)
			{
				// Transient errors such as ICMP port unreachable; keep listening
				continue;
			}

			try
			{
				HandleBeacon(result.Buffer, result.RemoteEndPoint.Address);
			}
			catch (Exception)
			{
				// A failing PeerFound handler must not stop discovery
			}
		}
	}

	private async Task AnnounceLoopAsync(UdpClient udp, CancellationToken cancellationToken)
	{
		var beacon = CreateBeacon();
		var target = new IPEndPoint(_broadcastAddress, _discoveryPort);
		using var timer = new PeriodicTimer(NetworkDefaults.BeaconInterval, _timeProvider);

		do
		{
			try
			{
				await udp.SendAsync(beacon, target, cancellationToken).ConfigureAwait(false);
			}
			catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
			{
				return;
			}
			catch (SocketException)
			{
				// No network yet; try again at the next tick
			}

			try
			{
				PruneExpiredPeers();
			}
			catch (Exception)
			{
				// A failing PeerLost handler must not stop the announcements
			}
		}
		while (await WaitAsync(timer, cancellationToken).ConfigureAwait(false));
	}

	private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken cancellationToken)
	{
		try
		{
			return await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
			return false;
		}
	}
}
