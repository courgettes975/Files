// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Collections.Concurrent;

namespace Nexus.Network.Security;

/// <summary>
/// A peer this instance was paired with.
/// </summary>
public sealed record TrustedPeer(Guid Id, string Fingerprint, string DisplayName, string MachineName, DateTimeOffset PairedAt);

/// <summary>
/// Remembers paired peers. The app persists it with its settings.
/// </summary>
public interface ITrustStore
{
	bool IsTrusted(Guid peerId, string? fingerprint);

	void Trust(TrustedPeer peer);

	bool Forget(Guid peerId);

	IReadOnlyCollection<TrustedPeer> GetAll();
}

/// <summary>
/// Trust store kept in memory; the app can load it from and save it to its settings.
/// </summary>
public sealed class InMemoryTrustStore : ITrustStore
{
	private readonly ConcurrentDictionary<Guid, TrustedPeer> _peers = new();

	public InMemoryTrustStore(IEnumerable<TrustedPeer>? peers = null)
	{
		foreach (var peer in peers ?? [])
			_peers[peer.Id] = peer;
	}

	/// <summary>Raised after a pairing is added or removed, so the app can save the store.</summary>
	public event EventHandler? Changed;

	public bool IsTrusted(Guid peerId, string? fingerprint)
		=> fingerprint is not null &&
			_peers.TryGetValue(peerId, out var peer) &&
			string.Equals(peer.Fingerprint, fingerprint, StringComparison.OrdinalIgnoreCase);

	public void Trust(TrustedPeer peer)
	{
		_peers[peer.Id] = peer;
		Changed?.Invoke(this, EventArgs.Empty);
	}

	public bool Forget(Guid peerId)
	{
		var removed = _peers.TryRemove(peerId, out _);
		if (removed)
			Changed?.Invoke(this, EventArgs.Empty);

		return removed;
	}

	public IReadOnlyCollection<TrustedPeer> GetAll()
		=> _peers.Values.ToArray();
}
