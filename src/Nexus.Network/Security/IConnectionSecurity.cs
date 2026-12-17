// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Network.Security;

/// <summary>
/// A connection after its security layer is set up.
/// </summary>
/// <param name="Stream">Stream to exchange frames on.</param>
/// <param name="LocalFingerprint">SHA-256 of this instance's certificate, or null without TLS.</param>
/// <param name="RemoteFingerprint">SHA-256 of the peer's certificate, or null without TLS.</param>
public sealed record SecureChannel(Stream Stream, string? LocalFingerprint, string? RemoteFingerprint) : IAsyncDisposable
{
	public ValueTask DisposeAsync()
		=> Stream.DisposeAsync();
}

/// <summary>
/// Wraps a raw TCP stream, for example in TLS, before any frame is exchanged.
/// </summary>
public interface IConnectionSecurity
{
	/// <summary>Whether chat and transfers require a paired peer.</summary>
	bool RequiresPairing { get; }

	ValueTask<SecureChannel> SecureServerStreamAsync(Stream stream, CancellationToken cancellationToken);

	ValueTask<SecureChannel> SecureClientStreamAsync(Stream stream, CancellationToken cancellationToken);
}

/// <summary>
/// No protection: frames travel in clear text. For tests only.
/// </summary>
public sealed class PlainConnectionSecurity : IConnectionSecurity
{
	public static PlainConnectionSecurity Instance { get; } = new();

	public bool RequiresPairing
		=> false;

	public ValueTask<SecureChannel> SecureServerStreamAsync(Stream stream, CancellationToken cancellationToken)
		=> ValueTask.FromResult(new SecureChannel(stream, null, null));

	public ValueTask<SecureChannel> SecureClientStreamAsync(Stream stream, CancellationToken cancellationToken)
		=> ValueTask.FromResult(new SecureChannel(stream, null, null));
}
