// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace Nexus.Network.Security;

/// <summary>
/// Mutual TLS with self-signed certificates. The certificate chain is not checked:
/// peers are trusted by fingerprint after pairing, see <see cref="ITrustStore"/>.
/// </summary>
public sealed class TlsConnectionSecurity : IConnectionSecurity
{
	private const string TargetHost = "nexus";

	private readonly X509Certificate2 _certificate;
	private readonly string _fingerprint;

	public TlsConnectionSecurity(X509Certificate2 certificate)
	{
		if (!certificate.HasPrivateKey)
			throw new ArgumentException("The certificate needs its private key.", nameof(certificate));

		_certificate = certificate;
		_fingerprint = NodeCertificate.GetFingerprint(certificate);
	}

	public bool RequiresPairing
		=> true;

	public async ValueTask<SecureChannel> SecureServerStreamAsync(Stream stream, CancellationToken cancellationToken)
	{
		var ssl = new SslStream(stream, false);
		try
		{
			await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
			{
				ServerCertificate = _certificate,
				ClientCertificateRequired = true,
				CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
				RemoteCertificateValidationCallback = static (_, certificate, _, _) => certificate is not null,
			}, cancellationToken).ConfigureAwait(false);

			return new SecureChannel(ssl, _fingerprint, GetRemoteFingerprint(ssl));
		}
		catch
		{
			await ssl.DisposeAsync().ConfigureAwait(false);
			throw;
		}
	}

	public async ValueTask<SecureChannel> SecureClientStreamAsync(Stream stream, CancellationToken cancellationToken)
	{
		var ssl = new SslStream(stream, false);
		try
		{
			await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
			{
				TargetHost = TargetHost,
				ClientCertificates = [_certificate],
				LocalCertificateSelectionCallback = (_, _, _, _, _) => _certificate,
				CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
				RemoteCertificateValidationCallback = static (_, certificate, _, _) => certificate is not null,
			}, cancellationToken).ConfigureAwait(false);

			return new SecureChannel(ssl, _fingerprint, GetRemoteFingerprint(ssl));
		}
		catch
		{
			await ssl.DisposeAsync().ConfigureAwait(false);
			throw;
		}
	}

	private static string GetRemoteFingerprint(SslStream ssl)
		=> ssl.RemoteCertificate is { } remote
			? NodeCertificate.GetFingerprint(remote)
			: throw new System.Security.Authentication.AuthenticationException("The peer sent no certificate.");
}
