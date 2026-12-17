// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Nexus.Cloud.Tests;

[TestClass]
public sealed class RemotePathTests
{
	[TestMethod]
	[DataRow(null, "/")]
	[DataRow("", "/")]
	[DataRow("docs", "/docs")]
	[DataRow("/docs/", "/docs")]
	[DataRow("\\docs\\a", "/docs/a")]
	[DataRow("/docs/./a/../b", "/docs/b")]
	[DataRow("/../..", "/")]
	public void Normalize(string? path, string expected)
		=> Assert.AreEqual(expected, RemotePath.Normalize(path));

	[TestMethod]
	public void CombineParentAndName()
	{
		Assert.AreEqual("/a/b c", RemotePath.Combine("/a/", "b c"));
		Assert.AreEqual("/a", RemotePath.GetParent("/a/b"));
		Assert.AreEqual("/", RemotePath.GetParent("/a"));
		Assert.IsNull(RemotePath.GetParent("/"));
		Assert.AreEqual("b", RemotePath.GetName("/a/b/"));
	}

	[TestMethod]
	public void ValidNames()
	{
		Assert.IsTrue(RemotePath.IsValidName("rapport.pdf"));
		Assert.IsFalse(RemotePath.IsValidName(".."));
		Assert.IsFalse(RemotePath.IsValidName("a/b"));
		Assert.IsFalse(RemotePath.IsValidName(" "));
	}

	[TestMethod]
	public void LocalNamesAndFreeNames()
	{
		Assert.AreEqual("a_b_", RemoteTransfer.ToLocalName("a:b?"));
		Assert.AreEqual("_", RemoteTransfer.ToLocalName("..."));

		var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "a.txt", "A (2).txt" };
		Assert.AreEqual("a (3).txt", RemoteTransfer.GetAvailableName("a.txt", existing));
		Assert.AreEqual("b.txt", RemoteTransfer.GetAvailableName("b.txt", existing));
	}
}
