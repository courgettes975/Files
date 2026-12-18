// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Security.Cryptography;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nexus.Security.Vault;

namespace Nexus.Security.Tests;

[TestClass]
public sealed class VaultTests
{
	// Few iterations keep the tests fast; the app uses VaultCrypto.DefaultIterations.
	private const int Iterations = 1000;

	private string _root = string.Empty;

	[TestInitialize]
	public void Setup()
	{
		_root = Path.Combine(Path.GetTempPath(), "nexus-vault-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(_root);
	}

	[TestCleanup]
	public void Cleanup()
		=> Directory.Delete(_root, true);

	private string VaultFolder
		=> Path.Combine(_root, "vault");

	private string WriteSource(string name, int size)
	{
		var path = Path.Combine(_root, "src", name);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllBytes(path, RandomNumberGenerator.GetBytes(size));
		return path;
	}

	[TestMethod]
	[DataRow(0)]
	[DataRow(100)]
	[DataRow(VaultCrypto.ChunkSize)]
	[DataRow(VaultCrypto.ChunkSize * 3 + 17)]
	public async Task AddThenExtract_GivesSameBytesAndDate(int size)
	{
		var source = WriteSource("a.bin", size);
		var date = new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc);
		File.SetLastWriteTimeUtc(source, date);

		using (var vault = EncryptedVault.Create(VaultFolder, "secret", Iterations))
			await vault.AddFileAsync(source, "docs/a.bin");

		using var reopened = EncryptedVault.Open(VaultFolder, "secret");
		var entry = reopened.Entries.Single();
		Assert.AreEqual("docs/a.bin", entry.Path);
		Assert.AreEqual(size, entry.Size);

		var target = Path.Combine(_root, "out", "a.bin");
		await reopened.ExtractAsync(entry, target);
		CollectionAssert.AreEqual(File.ReadAllBytes(source), File.ReadAllBytes(target));
		Assert.AreEqual(date, File.GetLastWriteTimeUtc(target));
	}

	[TestMethod]
	[DataRow("not json")]
	[DataRow("{\"Format\":1,\"Iterations\":1000,\"Salt\":\"%%%\",\"KeyNonce\":\"\",\"WrappedKey\":\"\",\"KeyTag\":\"\"}")]
	[DataRow("{\"Format\":1,\"Iterations\":2000000000,\"Salt\":\"AAAAAAAAAAAAAAAAAAAAAA==\"}")]
	[DataRow("{\"Format\":1,\"Iterations\":1000,\"Salt\":\"AAAAAAAAAAAAAAAAAAAAAA==\",\"KeyNonce\":\"AAAA\",\"WrappedKey\":\"AAAA\",\"KeyTag\":\"AAAA\"}")]
	public void DamagedHeader_ThrowsCorrupted(string header)
	{
		EncryptedVault.Create(VaultFolder, "secret", Iterations).Dispose();
		File.WriteAllText(Path.Combine(VaultFolder, EncryptedVault.HeaderFileName), header);
		Assert.ThrowsExactly<VaultCorruptedException>(() => EncryptedVault.Open(VaultFolder, "secret"));
	}

	[TestMethod]
	public async Task LockedVault_RefusesNewFiles()
	{
		var source = WriteSource("a.bin", 10);
		var vault = EncryptedVault.Create(VaultFolder, "secret", Iterations);
		vault.Dispose();

		await Assert.ThrowsExactlyAsync<ObjectDisposedException>(() => vault.AddFileAsync(source, "a.bin"));
		Assert.IsEmpty(Directory.GetFiles(Path.Combine(VaultFolder, EncryptedVault.DataFolderName)));
	}

	[TestMethod]
	public void WrongPassword_Throws()
	{
		EncryptedVault.Create(VaultFolder, "secret", Iterations).Dispose();
		Assert.ThrowsExactly<VaultPasswordException>(() => EncryptedVault.Open(VaultFolder, "Secret"));
	}

	[TestMethod]
	public async Task VaultFolder_DoesNotShowNamesOrContent()
	{
		var source = Path.Combine(_root, "src", "salaires-2026.txt");
		Directory.CreateDirectory(Path.GetDirectoryName(source)!);
		File.WriteAllText(source, "TEXTE-EN-CLAIR-123");
		using (var vault = EncryptedVault.Create(VaultFolder, "secret", Iterations))
			await vault.AddFileAsync(source, "salaires-2026.txt");

		foreach (var file in Directory.EnumerateFiles(VaultFolder, "*", SearchOption.AllDirectories))
		{
			Assert.IsFalse(file.Contains("salaires", StringComparison.OrdinalIgnoreCase), file);
			var text = System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(file));
			Assert.IsFalse(text.Contains("salaires") || text.Contains("TEXTE-EN-CLAIR"), file);
		}
	}

	[TestMethod]
	public async Task ChangedOrTruncatedData_IsDetected()
	{
		var source = WriteSource("b.bin", VaultCrypto.ChunkSize * 2 + 5);
		using var vault = EncryptedVault.Create(VaultFolder, "secret", Iterations);
		var entry = await vault.AddFileAsync(source, "b.bin");
		var data = Directory.GetFiles(Path.Combine(VaultFolder, EncryptedVault.DataFolderName)).Single();
		var original = File.ReadAllBytes(data);
		var target = Path.Combine(_root, "out.bin");

		var changed = (byte[])original.Clone();
		changed[100] ^= 1;
		File.WriteAllBytes(data, changed);
		await Assert.ThrowsExactlyAsync<VaultCorruptedException>(() => vault.ExtractAsync(entry, target));

		// Cut exactly after the full chunks: the final record is missing.
		File.WriteAllBytes(data, original[..(12 + 2 * (VaultCrypto.ChunkSize + VaultCrypto.TagSize))]);
		await Assert.ThrowsExactlyAsync<VaultCorruptedException>(() => vault.ExtractAsync(entry, target));
		Assert.IsFalse(File.Exists(target));
	}

	[TestMethod]
	public async Task SwappedFiles_AreDetected()
	{
		using var vault = EncryptedVault.Create(VaultFolder, "secret", Iterations);
		var a = await vault.AddFileAsync(WriteSource("a.bin", 50), "a.bin");
		var b = await vault.AddFileAsync(WriteSource("b.bin", 50), "b.bin");
		var dataA = Path.Combine(VaultFolder, EncryptedVault.DataFolderName, a.Id + ".nxv");
		var dataB = Path.Combine(VaultFolder, EncryptedVault.DataFolderName, b.Id + ".nxv");
		File.Copy(dataB, dataA, true);
		await Assert.ThrowsExactlyAsync<VaultCorruptedException>(() => vault.ExtractAsync(a, Path.Combine(_root, "x.bin")));
	}

	[TestMethod]
	public async Task RenameRemoveAndReplace_UpdateIndex()
	{
		using (var vault = EncryptedVault.Create(VaultFolder, "secret", Iterations))
		{
			var a = await vault.AddFileAsync(WriteSource("a.bin", 10), "a.bin");
			var b = await vault.AddFileAsync(WriteSource("b.bin", 10), "b.bin");
			vault.Rename(a, "dir/c.bin");
			Assert.ThrowsExactly<IOException>(() => vault.Rename(b, "DIR/C.bin"));
			vault.Remove(b);
			await vault.AddFileAsync(WriteSource("d.bin", 20), "dir/c.bin");
		}

		using var reopened = EncryptedVault.Open(VaultFolder, "secret");
		var entry = reopened.Entries.Single();
		Assert.AreEqual("dir/c.bin", entry.Path);
		Assert.AreEqual(20, entry.Size);
		Assert.AreEqual(1, Directory.GetFiles(Path.Combine(VaultFolder, EncryptedVault.DataFolderName)).Length);
	}

	[TestMethod]
	public async Task ChangePassword_KeepsFiles()
	{
		var source = WriteSource("a.bin", 1000);
		using (var vault = EncryptedVault.Create(VaultFolder, "old", Iterations))
		{
			await vault.AddFileAsync(source, "a.bin");
			Assert.ThrowsExactly<VaultPasswordException>(() => vault.ChangePassword("wrong", "new", Iterations));
			vault.ChangePassword("old", "new", Iterations);
		}

		Assert.ThrowsExactly<VaultPasswordException>(() => EncryptedVault.Open(VaultFolder, "old"));
		using var reopened = EncryptedVault.Open(VaultFolder, "new");
		var target = Path.Combine(_root, "a.out");
		await reopened.ExtractAsync(reopened.Entries.Single(), target);
		CollectionAssert.AreEqual(File.ReadAllBytes(source), File.ReadAllBytes(target));
	}

	[TestMethod]
	public async Task Folders_AddAndExtractKeepTree()
	{
		WriteSource(Path.Combine("photos", "2026", "x.jpg"), 30);
		WriteSource(Path.Combine("photos", "y.jpg"), 40);
		using var vault = EncryptedVault.Create(VaultFolder, "secret", Iterations);
		var added = await vault.AddFolderAsync(Path.Combine(_root, "src", "photos"), string.Empty);
		Assert.AreEqual(2, added.Count);
		CollectionAssert.AreEquivalent(new[] { "photos/2026/x.jpg", "photos/y.jpg" }, vault.Entries.Select(e => e.Path).ToArray());

		var output = Path.Combine(_root, "restored");
		Assert.AreEqual(2, await vault.ExtractFolderAsync("photos", output));
		Assert.IsTrue(File.Exists(Path.Combine(output, "2026", "x.jpg")));
		Assert.IsTrue(File.Exists(Path.Combine(output, "y.jpg")));
	}

	[TestMethod]
	[DataRow("../x")]
	[DataRow("a/../../x")]
	[DataRow("")]
	[DataRow("a/./b")]
	public void NormalizePath_RefusesEscapes(string path)
		=> Assert.ThrowsExactly<ArgumentException>(() => EncryptedVault.NormalizePath(path));

	[TestMethod]
	public void Create_RefusesNonEmptyFolder()
	{
		Directory.CreateDirectory(VaultFolder);
		File.WriteAllText(Path.Combine(VaultFolder, "x.txt"), "x");
		Assert.ThrowsExactly<IOException>(() => EncryptedVault.Create(VaultFolder, "secret", Iterations));
	}
}
