// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nexus.Network.Transfer;

namespace Nexus.Network.Tests;

[TestClass]
public sealed class TransferPathsTests
{
	[TestMethod]
	[DataRow("file.txt")]
	[DataRow("folder/sub/file.txt")]
	[DataRow("plan (2).dwg")]
	public void SafePathsAreAccepted(string path)
		=> Assert.IsTrue(TransferPaths.IsSafeRelativePath(path));

	[TestMethod]
	[DataRow("")]
	[DataRow("../evil.txt")]
	[DataRow("folder/../../evil.txt")]
	[DataRow("/etc/passwd")]
	[DataRow("C:/Windows/evil.dll")]
	[DataRow("folder\\evil.txt")]
	[DataRow("folder//file.txt")]
	[DataRow("name.")]
	[DataRow("a/./b")]
	[DataRow("CON")]
	[DataRow("folder/nul.txt")]
	[DataRow("com1.log")]
	[DataRow("LPT9")]
	public void UnsafePathsAreRejected(string path)
		=> Assert.IsFalse(TransferPaths.IsSafeRelativePath(path));

	[TestMethod]
	public void ResolveStaysInDestination()
	{
		var root = Path.Combine(Path.GetTempPath(), "nexus-root");
		var resolved = TransferPaths.Resolve(root, "a/b.txt");

		Assert.AreEqual(Path.Combine(Path.GetFullPath(root), "a", "b.txt"), resolved);
		Assert.ThrowsExactly<InvalidDataException>(() => TransferPaths.Resolve(root, "../b.txt"));
	}

	[TestMethod]
	public void ExpandKeepsFolderName()
	{
		var root = Directory.CreateTempSubdirectory("nexus-expand").FullName;
		try
		{
			var folder = Directory.CreateDirectory(Path.Combine(root, "Projet")).FullName;
			Directory.CreateDirectory(Path.Combine(folder, "Plans"));
			File.WriteAllText(Path.Combine(folder, "notes.txt"), "a");
			File.WriteAllText(Path.Combine(folder, "Plans", "rdc.dwg"), "b");

			var files = TransferPaths.Expand([folder]).Select(f => f.RelativePath).ToArray();

			CollectionAssert.AreEquivalent(new[] { "Projet/notes.txt", "Projet/Plans/rdc.dwg" }, files);
		}
		finally
		{
			Directory.Delete(root, true);
		}
	}

	[TestMethod]
	public void AvailablePathAddsCounter()
	{
		var root = Directory.CreateTempSubdirectory("nexus-available").FullName;
		try
		{
			var path = Path.Combine(root, "plan.pdf");
			Assert.AreEqual(path, TransferPaths.GetAvailablePath(path));

			File.WriteAllText(path, "x");
			Assert.AreEqual(Path.Combine(root, "plan (2).pdf"), TransferPaths.GetAvailablePath(path));
		}
		finally
		{
			Directory.Delete(root, true);
		}
	}
}
