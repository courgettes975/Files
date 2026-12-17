// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Nexus.Network.Security;

/// <summary>
/// Short code both users see while pairing. It depends on both certificates and on fresh nonces,
/// the initiator's nonce being committed before the responder's is known, so a man in the middle
/// has one chance in a million to make both screens show the same code.
/// </summary>
public static class PairingCode
{
	public const int NonceLength = 32;

	public static byte[] CreateNonce()
		=> RandomNumberGenerator.GetBytes(NonceLength);

	public static string Commit(byte[] nonce)
		=> Convert.ToHexStringLower(SHA256.HashData(nonce));

	public static bool MatchesCommitment(byte[] nonce, string? commitment)
		=> commitment is not null &&
			nonce.Length == NonceLength &&
			CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Commit(nonce)), Encoding.ASCII.GetBytes(commitment));

	/// <summary>Six-digit code, zero-padded.</summary>
	public static string Compute(string initiatorFingerprint, string responderFingerprint, byte[] initiatorNonce, byte[] responderNonce)
	{
		using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		hash.AppendData(Encoding.UTF8.GetBytes($"NEXUS-PAIR-1|{initiatorFingerprint.ToLowerInvariant()}|{responderFingerprint.ToLowerInvariant()}|"));
		hash.AppendData(initiatorNonce);
		hash.AppendData(responderNonce);

		var value = BinaryPrimitives.ReadUInt32BigEndian(hash.GetHashAndReset());
		return (value % 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
	}

	/// <summary>Compares a typed code, ignoring spaces.</summary>
	public static bool AreEqual(string expected, string? typed)
	{
		if (typed is null)
			return false;

		var normalized = new string(typed.Where(c => !char.IsWhiteSpace(c)).ToArray());
		return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(normalized));
	}
}
