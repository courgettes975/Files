// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Nexus.Cloud.Remote;

/// <summary>
/// A server key or certificate that no authority vouches for, shown to the user.
/// </summary>
/// <param name="PreviousFingerprint">Fingerprint accepted before, when the server's key changed.</param>
public sealed record RemoteTrustRequest(string Host, string Fingerprint, string? PreviousFingerprint)
{
	public bool HasChanged
		=> PreviousFingerprint is not null;
}

/// <summary>
/// Asks the user whether to trust a server. Called on a background thread; may block until the user answers.
/// </summary>
public delegate bool RemoteTrustPrompt(RemoteTrustRequest request);

/// <summary>
/// Decides whether a server key or certificate is trusted, and remembers a newly accepted one.
/// </summary>
public sealed class RemoteTrustGate(RemoteConnection connection, RemoteTrustPrompt? prompt)
{
	/// <summary>Fingerprint accepted by the user during this session; to save in the connection.</summary>
	public string? NewTrustedFingerprint { get; private set; }

	public bool Check(string fingerprint, bool trustedBySystem)
	{
		if (trustedBySystem)
			return true;

		if (string.Equals(fingerprint, NewTrustedFingerprint ?? connection.TrustedFingerprint, StringComparison.Ordinal))
			return true;

		if (prompt is null || !prompt(new RemoteTrustRequest(connection.Host, fingerprint, connection.TrustedFingerprint)))
			return false;

		NewTrustedFingerprint = fingerprint;
		return true;
	}

	public static string CertificateFingerprint(X509Certificate certificate)
	{
		var hash = SHA256.HashData(certificate.GetRawCertData());
		return "SHA256:" + Convert.ToHexString(hash);
	}
}
