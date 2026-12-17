// Copyright (c) NEXUS
// Licensed under the MIT License.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Nexus.Security.Vault
{
	/// <summary>
	/// AES-256-GCM primitives of the vault format.
	/// </summary>
	/// <remarks>
	/// A file is "NXV1" + 8-byte nonce prefix + records. Each record is one 64 KiB chunk (the last one is shorter,
	/// possibly empty) followed by its 16-byte tag. The nonce is the prefix plus the chunk index, and the associated
	/// data binds the file id, the index and a final flag, so chunks cannot be reordered, swapped or cut off.
	/// </remarks>
	public static class VaultCrypto
	{
		public const int ChunkSize = 64 * 1024;
		public const int KeySize = 32;
		public const int NonceSize = 12;
		public const int TagSize = 16;
		public const int DefaultIterations = 600_000;

		private static readonly byte[] Magic = "NXV1"u8.ToArray();
		private static readonly byte[] KeyWrapContext = "NEXUS-VAULT-KEY-1"u8.ToArray();
		private static readonly byte[] IndexContext = "NEXUS-VAULT-INDEX-1"u8.ToArray();

		public static byte[] DeriveKeyFromPassword(string password, byte[] salt, int iterations)
			=> Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, KeySize);

		public static byte[] DeriveFileKey(byte[] masterKey, string fileId)
			=> HKDF.DeriveKey(HashAlgorithmName.SHA256, masterKey, KeySize, Encoding.UTF8.GetBytes(fileId), "file"u8.ToArray());

		public static byte[] DeriveIndexKey(byte[] masterKey)
			=> HKDF.DeriveKey(HashAlgorithmName.SHA256, masterKey, KeySize, null, "index"u8.ToArray());

		public static (byte[] Nonce, byte[] Cipher, byte[] Tag) WrapKey(byte[] passwordKey, byte[] masterKey)
		{
			var nonce = RandomNumberGenerator.GetBytes(NonceSize);
			var cipher = new byte[masterKey.Length];
			var tag = new byte[TagSize];
			using var aes = new AesGcm(passwordKey, TagSize);
			aes.Encrypt(nonce, masterKey, cipher, tag, KeyWrapContext);
			return (nonce, cipher, tag);
		}

		/// <exception cref="VaultPasswordException">The password key does not open the wrapped key.</exception>
		public static byte[] UnwrapKey(byte[] passwordKey, byte[] nonce, byte[] cipher, byte[] tag)
		{
			var key = new byte[cipher.Length];
			try
			{
				using var aes = new AesGcm(passwordKey, TagSize);
				aes.Decrypt(nonce, cipher, tag, key, KeyWrapContext);
				return key;
			}
			catch (AuthenticationTagMismatchException)
			{
				throw new VaultPasswordException();
			}
		}

		/// <summary>Encrypts a small blob: nonce + tag + cipher.</summary>
		public static byte[] SealIndex(byte[] indexKey, byte[] plain)
		{
			var result = new byte[NonceSize + TagSize + plain.Length];
			var nonce = result.AsSpan(0, NonceSize);
			RandomNumberGenerator.Fill(nonce);
			using var aes = new AesGcm(indexKey, TagSize);
			aes.Encrypt(nonce, plain, result.AsSpan(NonceSize + TagSize), result.AsSpan(NonceSize, TagSize), IndexContext);
			return result;
		}

		public static byte[] OpenIndex(byte[] indexKey, byte[] sealedData)
		{
			if (sealedData.Length < NonceSize + TagSize)
				throw new VaultCorruptedException("The vault index is damaged.");

			var plain = new byte[sealedData.Length - NonceSize - TagSize];
			try
			{
				using var aes = new AesGcm(indexKey, TagSize);
				aes.Decrypt(sealedData.AsSpan(0, NonceSize), sealedData.AsSpan(NonceSize + TagSize), sealedData.AsSpan(NonceSize, TagSize), plain, IndexContext);
				return plain;
			}
			catch (AuthenticationTagMismatchException)
			{
				throw new VaultCorruptedException("The vault index is damaged.");
			}
		}

		public static async Task EncryptAsync(byte[] fileKey, string fileId, Stream input, Stream output, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
		{
			var prefix = RandomNumberGenerator.GetBytes(8);
			await output.WriteAsync(Magic, cancellationToken);
			await output.WriteAsync(prefix, cancellationToken);

			using var aes = new AesGcm(fileKey, TagSize);
			var plain = new byte[ChunkSize];
			var record = new byte[ChunkSize + TagSize];
			var nonce = new byte[NonceSize];
			var id = Encoding.UTF8.GetBytes(fileId);
			long done = 0;
			for (uint index = 0; ; index++)
			{
				var read = await input.ReadAtLeastAsync(plain, ChunkSize, false, cancellationToken);
				var final = read < ChunkSize;
				MakeNonce(prefix, index, nonce);
				aes.Encrypt(nonce, plain.AsSpan(0, read), record.AsSpan(0, read), record.AsSpan(read, TagSize), MakeAad(id, index, final));
				await output.WriteAsync(record.AsMemory(0, read + TagSize), cancellationToken);
				done += read;
				progress?.Report(done);
				if (final)
					break;
			}

			CryptographicOperations.ZeroMemory(plain);
		}

		/// <exception cref="VaultCorruptedException">The data was changed, cut off or belongs to another file.</exception>
		public static async Task DecryptAsync(byte[] fileKey, string fileId, Stream input, Stream output, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
		{
			var head = new byte[Magic.Length + 8];
			if (await input.ReadAtLeastAsync(head, head.Length, false, cancellationToken) < head.Length || !head.AsSpan(0, Magic.Length).SequenceEqual(Magic))
				throw new VaultCorruptedException("Not a vault file.");

			var prefix = head.AsSpan(Magic.Length).ToArray();
			using var aes = new AesGcm(fileKey, TagSize);
			var record = new byte[ChunkSize + TagSize];
			var plain = new byte[ChunkSize];
			var nonce = new byte[NonceSize];
			var id = Encoding.UTF8.GetBytes(fileId);
			long done = 0;
			for (uint index = 0; ; index++)
			{
				var read = await input.ReadAtLeastAsync(record, record.Length, false, cancellationToken);
				if (read < TagSize)
					throw new VaultCorruptedException("The vault file is incomplete.");

				var final = read < record.Length;
				var length = read - TagSize;
				MakeNonce(prefix, index, nonce);
				try
				{
					aes.Decrypt(nonce, record.AsSpan(0, length), record.AsSpan(length, TagSize), plain.AsSpan(0, length), MakeAad(id, index, final));
				}
				catch (AuthenticationTagMismatchException)
				{
					throw new VaultCorruptedException("The vault file was changed or is damaged.");
				}

				await output.WriteAsync(plain.AsMemory(0, length), cancellationToken);
				done += length;
				progress?.Report(done);
				if (final)
					break;
			}

			CryptographicOperations.ZeroMemory(plain);
		}

		private static void MakeNonce(byte[] prefix, uint index, byte[] nonce)
		{
			prefix.CopyTo(nonce, 0);
			BinaryPrimitives.WriteUInt32BigEndian(nonce.AsSpan(8), index);
		}

		private static byte[] MakeAad(byte[] id, uint index, bool final)
		{
			var aad = new byte[id.Length + 5];
			id.CopyTo(aad, 0);
			BinaryPrimitives.WriteUInt32BigEndian(aad.AsSpan(id.Length), index);
			aad[^1] = final ? (byte)1 : (byte)0;
			return aad;
		}
	}
}
