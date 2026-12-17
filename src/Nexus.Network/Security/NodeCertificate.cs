// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Nexus.Network.Security;

/// <summary>
/// Creates and loads the self-signed certificate that identifies this instance in TLS.
/// The app keeps the exported bytes so the certificate, and the pairings based on it, survive restarts.
/// </summary>
public static class NodeCertificate
{
	public static X509Certificate2 Create(Guid nodeId)
	{
		using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
		var request = new CertificateRequest($"CN=NEXUS {nodeId:D}", key, HashAlgorithmName.SHA256);
		request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
		request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
		request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
			[new Oid("1.3.6.1.5.5.7.3.1"), new Oid("1.3.6.1.5.5.7.3.2")], // Server and client authentication
			false));

		var now = DateTimeOffset.UtcNow;
		using var certificate = request.CreateSelfSigned(now.AddDays(-1), now.AddYears(20));

		// Windows TLS needs a key that is not ephemeral: round-trip through PKCS#12
		return Load(Export(certificate));
	}

	public static byte[] Export(X509Certificate2 certificate)
		=> certificate.Export(X509ContentType.Pkcs12);

	public static X509Certificate2 Load(byte[] pkcs12)
		=> X509CertificateLoader.LoadPkcs12(pkcs12, null, X509KeyStorageFlags.Exportable);

	/// <summary>Lowercase hexadecimal SHA-256 of the certificate.</summary>
	public static string GetFingerprint(X509Certificate certificate)
		=> certificate.GetCertHashString(HashAlgorithmName.SHA256).ToLowerInvariant();
}
