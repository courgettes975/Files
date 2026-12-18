// Copyright (c) NEXUS
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Nexus.Security.Vault
{
	/// <summary>
	/// An unlocked vault: a folder holding vault.json, an encrypted index and one encrypted file per entry.
	/// File names, sizes and dates are only in the encrypted index.
	/// </summary>
	public sealed class EncryptedVault : IDisposable
	{
		public const string HeaderFileName = "vault.json";
		public const string IndexFileName = "index.nxv";
		public const string DataFolderName = "data";
		private const string DataExtension = ".nxv";
		private const int MaxIterations = 10_000_000;

		private readonly Lock _lock = new();
		private readonly List<VaultEntry> _entries;
		private byte[] _masterKey;
		private byte[] _indexKey;

		private EncryptedVault(string folder, byte[] masterKey, List<VaultEntry> entries)
		{
			Folder = folder;
			_masterKey = masterKey;
			_indexKey = VaultCrypto.DeriveIndexKey(masterKey);
			_entries = entries;
		}

		public string Folder { get; }

		public bool IsDisposed { get; private set; }

		public IReadOnlyList<VaultEntry> Entries
		{
			get
			{
				lock (_lock)
					return [.. _entries.OrderBy(e => e.Path, StringComparer.OrdinalIgnoreCase)];
			}
		}

		public static bool IsVault(string folder)
			=> File.Exists(Path.Combine(folder, HeaderFileName));

		/// <summary>Creates a vault in an empty or new folder.</summary>
		public static EncryptedVault Create(string folder, string password, int iterations = VaultCrypto.DefaultIterations)
		{
			ArgumentException.ThrowIfNullOrEmpty(password);
			if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
				throw new IOException("The vault folder must be empty.");

			Directory.CreateDirectory(Path.Combine(folder, DataFolderName));
			var masterKey = RandomNumberGenerator.GetBytes(VaultCrypto.KeySize);
			WriteHeader(folder, password, masterKey, iterations);
			var vault = new EncryptedVault(folder, masterKey, []);
			vault.SaveIndex();
			return vault;
		}

		/// <exception cref="VaultPasswordException">Wrong password.</exception>
		public static EncryptedVault Open(string folder, string password)
		{
			var (header, salt, keyNonce, wrappedKey, keyTag) = ReadHeader(folder);
			var passwordKey = VaultCrypto.DeriveKeyFromPassword(password, salt, header.Iterations);
			try
			{
				var masterKey = VaultCrypto.UnwrapKey(passwordKey, keyNonce, wrappedKey, keyTag);
				var indexPath = Path.Combine(folder, IndexFileName);
				List<VaultEntry> entries = [];
				if (File.Exists(indexPath))
				{
					var plain = VaultCrypto.OpenIndex(VaultCrypto.DeriveIndexKey(masterKey), File.ReadAllBytes(indexPath));
					try
					{
						entries = JsonSerializer.Deserialize(plain, VaultJsonContext.Default.ListVaultEntry) ?? [];
					}
					catch (JsonException)
					{
						throw new VaultCorruptedException("The vault index is damaged.");
					}
					finally
					{
						CryptographicOperations.ZeroMemory(plain);
					}

					// The index is authenticated, but an entry must still never point outside the data folder
					if (entries.Any(e => e is null || e.Id is null || e.Id.Length != 32 || !e.Id.All(char.IsAsciiHexDigit) || e.Path is null))
						throw new VaultCorruptedException("The vault index is damaged.");
				}

				Directory.CreateDirectory(Path.Combine(folder, DataFolderName));
				return new EncryptedVault(folder, masterKey, entries);
			}
			finally
			{
				CryptographicOperations.ZeroMemory(passwordKey);
			}
		}

		/// <summary>Turns a relative path into the vault form ("a/b.txt"), refusing anything that could leave a folder.</summary>
		public static string NormalizePath(string path)
		{
			var parts = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
			if (parts.Length == 0 || parts.Any(p => p is "." or ".." || p.Contains(':') || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || p != p.TrimEnd(' ', '.')))
				throw new ArgumentException($"Invalid path in vault: {path}", nameof(path));

			return string.Join('/', parts);
		}

		/// <summary>Encrypts a file into the vault. An entry with the same path is replaced.</summary>
		public async Task<VaultEntry> AddFileAsync(string sourceFile, string vaultPath, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
		{
			ThrowIfDisposed();
			vaultPath = NormalizePath(vaultPath);
			var info = new FileInfo(sourceFile);
			var id = Guid.NewGuid().ToString("N");
			var target = DataPath(id);
			var temp = target + ".tmp";
			var key = DeriveFileKey(id);
			try
			{
				await using (var input = new FileStream(sourceFile, FileMode.Open, FileAccess.Read, FileShare.Read, 1, true))
				await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, true))
					await VaultCrypto.EncryptAsync(key, id, input, output, progress, cancellationToken);

				File.Move(temp, target);
			}
			catch
			{
				TryDelete(temp);
				throw;
			}
			finally
			{
				CryptographicOperations.ZeroMemory(key);
			}

			var entry = new VaultEntry(id, vaultPath, info.Length, info.LastWriteTimeUtc, DateTimeOffset.UtcNow);
			VaultEntry? replaced;
			lock (_lock)
			{
				if (IsDisposed)
				{
					// Locked during the copy: the index key is gone, drop the new data
					TryDelete(target);
					ThrowIfDisposed();
				}

				replaced = _entries.FirstOrDefault(e => string.Equals(e.Path, vaultPath, StringComparison.OrdinalIgnoreCase));
				if (replaced is not null)
					_entries.Remove(replaced);

				_entries.Add(entry);
				SaveIndex();
			}

			if (replaced is not null)
				TryDelete(DataPath(replaced.Id));

			return entry;
		}

		/// <summary>Encrypts every file of a folder, under "prefix/folder name/...".</summary>
		public async Task<IReadOnlyList<VaultEntry>> AddFolderAsync(string sourceFolder, string prefix, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
		{
			var root = Path.GetFullPath(sourceFolder).TrimEnd(Path.DirectorySeparatorChar);
			var baseName = Path.GetFileName(root);
			var basePath = string.IsNullOrEmpty(prefix) ? baseName : $"{prefix.TrimEnd('/')}/{baseName}";
			var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
			List<VaultEntry> added = [];
			foreach (var file in Directory.EnumerateFiles(root, "*", options))
			{
				cancellationToken.ThrowIfCancellationRequested();
				progress?.Report(file);
				added.Add(await AddFileAsync(file, $"{basePath}/{Path.GetRelativePath(root, file)}", null, cancellationToken));
			}

			return added;
		}

		/// <summary>Decrypts an entry to a file and restores its modification date.</summary>
		public async Task ExtractAsync(VaultEntry entry, string destinationFile, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
		{
			var key = DeriveFileKey(entry.Id);
			var temp = destinationFile + ".nexustmp";
			try
			{
				Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destinationFile))!);
				await using (var input = new FileStream(DataPath(entry.Id), FileMode.Open, FileAccess.Read, FileShare.Read, 1, true))
				await using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1, true))
					await VaultCrypto.DecryptAsync(key, entry.Id, input, output, progress, cancellationToken);

				File.Move(temp, destinationFile, true);
				File.SetLastWriteTimeUtc(destinationFile, entry.Modified.UtcDateTime);
			}
			catch
			{
				TryDelete(temp);
				throw;
			}
			finally
			{
				CryptographicOperations.ZeroMemory(key);
			}
		}

		/// <summary>Decrypts the entries under a vault folder ("" for all) into a destination folder, keeping the tree.</summary>
		public async Task<int> ExtractFolderAsync(string vaultFolder, string destinationFolder, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
		{
			var prefix = string.IsNullOrEmpty(vaultFolder) ? string.Empty : NormalizePath(vaultFolder) + "/";
			var root = Path.GetFullPath(destinationFolder);
			var count = 0;
			foreach (var entry in Entries.Where(e => e.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
			{
				cancellationToken.ThrowIfCancellationRequested();
				var relative = NormalizePath(entry.Path[prefix.Length..]);
				var target = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
				if (!target.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
					continue;

				progress?.Report(entry.Path);
				await ExtractAsync(entry, target, null, cancellationToken);
				count++;
			}

			return count;
		}

		public void Remove(VaultEntry entry)
		{
			lock (_lock)
			{
				ThrowIfDisposed();
				if (_entries.RemoveAll(e => e.Id == entry.Id) == 0)
					return;

				SaveIndex();
			}

			TryDelete(DataPath(entry.Id));
		}

		public VaultEntry Rename(VaultEntry entry, string newPath)
		{
			newPath = NormalizePath(newPath);
			lock (_lock)
			{
				ThrowIfDisposed();
				if (_entries.Any(e => e.Id != entry.Id && string.Equals(e.Path, newPath, StringComparison.OrdinalIgnoreCase)))
					throw new IOException($"An entry named {newPath} already exists.");

				var index = _entries.FindIndex(e => e.Id == entry.Id);
				if (index < 0)
					throw new FileNotFoundException(entry.Path);

				var renamed = _entries[index] with { Path = newPath };
				_entries[index] = renamed;
				SaveIndex();
				return renamed;
			}
		}

		/// <summary>Wraps the same master key with a new password; the files are not encrypted again.</summary>
		/// <exception cref="VaultPasswordException">The current password is wrong.</exception>
		public void ChangePassword(string currentPassword, string newPassword, int iterations = VaultCrypto.DefaultIterations)
		{
			ThrowIfDisposed();
			ArgumentException.ThrowIfNullOrEmpty(newPassword);
			Open(Folder, currentPassword).Dispose();
			lock (_lock)
			{
				ThrowIfDisposed();
				WriteHeader(Folder, newPassword, _masterKey, iterations);
			}
		}

		/// <summary>Forgets the keys. Waits for an index write in progress, so a key is never used while it is erased.</summary>
		public void Dispose()
		{
			lock (_lock)
			{
				if (IsDisposed)
					return;

				IsDisposed = true;
				CryptographicOperations.ZeroMemory(_masterKey);
				CryptographicOperations.ZeroMemory(_indexKey);
				_masterKey = [];
				_indexKey = [];
			}
		}

		private byte[] DeriveFileKey(string id)
		{
			lock (_lock)
			{
				ThrowIfDisposed();
				return VaultCrypto.DeriveFileKey(_masterKey, id);
			}
		}

		private string DataPath(string id)
			=> Path.Combine(Folder, DataFolderName, id + DataExtension);

		private void SaveIndex()
		{
			var plain = JsonSerializer.SerializeToUtf8Bytes(_entries, VaultJsonContext.Default.ListVaultEntry);
			var path = Path.Combine(Folder, IndexFileName);
			File.WriteAllBytes(path + ".tmp", VaultCrypto.SealIndex(_indexKey, plain));
			File.Move(path + ".tmp", path, true);
			CryptographicOperations.ZeroMemory(plain);
		}

		private static void WriteHeader(string folder, string password, byte[] masterKey, int iterations)
		{
			var salt = RandomNumberGenerator.GetBytes(16);
			var passwordKey = VaultCrypto.DeriveKeyFromPassword(password, salt, iterations);
			var (nonce, cipher, tag) = VaultCrypto.WrapKey(passwordKey, masterKey);
			CryptographicOperations.ZeroMemory(passwordKey);
			var header = new VaultHeader
			{
				Iterations = iterations,
				Salt = Convert.ToBase64String(salt),
				KeyNonce = Convert.ToBase64String(nonce),
				WrappedKey = Convert.ToBase64String(cipher),
				KeyTag = Convert.ToBase64String(tag),
			};
			var path = Path.Combine(folder, HeaderFileName);
			File.WriteAllBytes(path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(header, VaultJsonContext.Default.VaultHeader));
			File.Move(path + ".tmp", path, true);
		}

		/// <summary>Reads vault.json, which is not authenticated: every value is checked before use.</summary>
		private static (VaultHeader Header, byte[] Salt, byte[] KeyNonce, byte[] WrappedKey, byte[] KeyTag) ReadHeader(string folder)
		{
			var path = Path.Combine(folder, HeaderFileName);
			if (!File.Exists(path))
				throw new FileNotFoundException("No vault in this folder.", path);

			try
			{
				var header = JsonSerializer.Deserialize(File.ReadAllBytes(path), VaultJsonContext.Default.VaultHeader);

				// The iteration cap keeps a tampered header from freezing the app for hours
				if (header is null || header.Format != 1 || header.Iterations is < 1 or > MaxIterations)
					throw new VaultCorruptedException("Unsupported vault format.");

				var salt = Convert.FromBase64String(header.Salt ?? string.Empty);
				var keyNonce = Convert.FromBase64String(header.KeyNonce ?? string.Empty);
				var wrappedKey = Convert.FromBase64String(header.WrappedKey ?? string.Empty);
				var keyTag = Convert.FromBase64String(header.KeyTag ?? string.Empty);
				if (salt.Length < 16 || keyNonce.Length != VaultCrypto.NonceSize || wrappedKey.Length != VaultCrypto.KeySize || keyTag.Length != VaultCrypto.TagSize)
					throw new VaultCorruptedException("The vault header is damaged.");

				return (header, salt, keyNonce, wrappedKey, keyTag);
			}
			catch (Exception ex) when (ex is JsonException or FormatException)
			{
				throw new VaultCorruptedException("The vault header is damaged.");
			}
		}

		private void ThrowIfDisposed()
			=> ObjectDisposedException.ThrowIf(IsDisposed, this);

		private static void TryDelete(string path)
		{
			try
			{
				File.Delete(path);
			}
			catch (IOException)
			{
			}
			catch (UnauthorizedAccessException)
			{
			}
		}
	}
}
