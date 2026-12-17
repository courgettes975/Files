// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Security.Cryptography;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nexus.Security.Shred;

namespace Nexus.Security.Tests;

[TestClass]
public sealed class ShredTests
{
	private string _root = string.Empty;

	[TestInitialize]
	public void Setup()
	{
		_root = Path.Combine(Path.GetTempPath(), "nexus-shred-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(_root);
	}

	[TestCleanup]
	public void Cleanup()
		=> Directory.Delete(_root, true);

	private string Write(string relative, int size)
	{
		var path = Path.Combine(_root, relative);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllBytes(path, RandomNumberGenerator.GetBytes(size));
		return path;
	}

	[TestMethod]
	public async Task ErasesFile()
	{
		var file = Write("secret.txt", 3 * 1024 * 1024 + 17);

		var result = await SecureEraser.EraseAsync([file], passes: 2);

		Assert.AreEqual(1, result.FilesErased);
		Assert.AreEqual(0, result.Failures.Count);
		Assert.IsFalse(File.Exists(file));
		Assert.AreEqual(0, Directory.GetFileSystemEntries(_root).Length);
	}

	[TestMethod]
	public async Task ErasesFolderRecursively()
	{
		var folder = Path.Combine(_root, "dossier");
		Write("dossier/a.bin", 10);
		Write("dossier/sous/b.bin", 0);
		Write("dossier/sous/plus/c.bin", 5000);
		Directory.CreateDirectory(Path.Combine(folder, "vide"));

		var progress = new List<ShredProgress>();
		var result = await SecureEraser.EraseAsync([folder], progress: new SyncProgress(progress));

		Assert.AreEqual(3, result.FilesErased);
		Assert.AreEqual(4, result.FoldersRemoved);
		Assert.AreEqual(0, result.Failures.Count);
		Assert.IsFalse(Directory.Exists(folder));
		Assert.AreEqual(3, progress[^1].FilesDone);
	}

	[TestMethod]
	public async Task ErasesReadOnlyFile()
	{
		var file = Write("lecture.txt", 100);
		File.SetAttributes(file, FileAttributes.ReadOnly);

		var result = await SecureEraser.EraseAsync([file]);

		Assert.AreEqual(1, result.FilesErased);
		Assert.IsFalse(File.Exists(file));
	}

	[TestMethod]
	public async Task RemovesLinkWithoutTouchingTarget()
	{
		var target = Write("cible/garder.txt", 50);
		var content = File.ReadAllBytes(target);
		var link = Path.Combine(_root, "lien.txt");
		try
		{
			File.CreateSymbolicLink(link, target);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Assert.Inconclusive("Symbolic links are not allowed here.");
		}

		var result = await SecureEraser.EraseAsync([link]);

		Assert.AreEqual(0, result.FilesErased);
		Assert.IsFalse(File.Exists(link));
		CollectionAssert.AreEqual(content, File.ReadAllBytes(target));
	}

	[TestMethod]
	public async Task ReportsMissingPath()
	{
		var result = await SecureEraser.EraseAsync([Path.Combine(_root, "absent")]);

		Assert.AreEqual(1, result.Failures.Count);
	}

	private sealed class SyncProgress(List<ShredProgress> items) : IProgress<ShredProgress>
	{
		public void Report(ShredProgress value)
			=> items.Add(value);
	}
}
