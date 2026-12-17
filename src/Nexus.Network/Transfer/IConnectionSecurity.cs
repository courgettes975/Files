// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Network.Transfer;

/// <summary>
/// Wraps a raw TCP stream, for example in TLS, before any frame is exchanged.
/// </summary>
public interface IConnectionSecurity
{
	ValueTask<Stream> SecureServerStreamAsync(Stream stream, IPAddress remoteAddress, CancellationToken cancellationToken);

	ValueTask<Stream> SecureClientStreamAsync(Stream stream, IPEndPoint remoteEndPoint, CancellationToken cancellationToken);
}

/// <summary>
/// No protection: frames travel in clear text.
/// </summary>
public sealed class PlainConnectionSecurity : IConnectionSecurity
{
	public static PlainConnectionSecurity Instance { get; } = new();

	public ValueTask<Stream> SecureServerStreamAsync(Stream stream, IPAddress remoteAddress, CancellationToken cancellationToken)
		=> ValueTask.FromResult(stream);

	public ValueTask<Stream> SecureClientStreamAsync(Stream stream, IPEndPoint remoteEndPoint, CancellationToken cancellationToken)
		=> ValueTask.FromResult(stream);
}
