// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Operations.Tests;

[TestClass]
public sealed class SpaceTests
{
	[TestMethod]
	public void ScansSizesLargestFirst()
	{
		using var folder = new TempFolder();
		Directory.CreateDirectory(Path.Combine(folder.Path, "big"));
		Directory.CreateDirectory(Path.Combine(folder.Path, "small", "deep"));
		File.WriteAllBytes(Path.Combine(folder.Path, "big", "a.bin"), new byte[3000]);
		File.WriteAllBytes(Path.Combine(folder.Path, "small", "deep", "b.bin"), new byte[200]);
		File.WriteAllBytes(Path.Combine(folder.Path, "root.bin"), new byte[1000]);

		var root = SpaceScanner.Scan(folder.Path);
		Assert.AreEqual(4200L, root.Size);
		Assert.AreEqual(3L, root.FileCount);
		CollectionAssert.AreEqual(new[] { "big", "root.bin", "small" }, root.Children.Select(child => child.Name).ToArray());
		Assert.AreEqual(200L, root.Children[2].Size);
		Assert.AreSame(root, root.Children[0].Parent);

		var largest = SpaceScanner.LargestFiles(root, 2);
		CollectionAssert.AreEqual(new[] { "a.bin", "root.bin" }, largest.Select(file => file.Name).ToArray());

		var foldersOnly = SpaceScanner.Scan(folder.Path, keepFiles: false);
		Assert.AreEqual(4200L, foldersOnly.Size);
		Assert.IsTrue(foldersOnly.Children.All(child => child.IsFolder));
	}

	[TestMethod]
	public void TreemapFillsTheAreaProportionally()
	{
		var sizes = new double[] { 6, 6, 4, 3, 2, 2, 1, 0 };
		var rects = Treemap.Layout(sizes, 600, 400);
		Assert.HasCount(7, rects);

		var total = sizes.Sum();
		foreach (var rect in rects)
		{
			Assert.AreEqual(sizes[rect.Index] / total * 600 * 400, rect.Width * rect.Height, 0.001);
			Assert.IsGreaterThanOrEqualTo(-0.001, rect.X);
			Assert.IsGreaterThanOrEqualTo(-0.001, rect.Y);
			Assert.IsLessThanOrEqualTo(600.001, rect.X + rect.Width);
			Assert.IsLessThanOrEqualTo(400.001, rect.Y + rect.Height);
		}

		// No two rectangles overlap.
		for (var i = 0; i < rects.Count; i++)
			for (var j = i + 1; j < rects.Count; j++)
			{
				var a = rects[i];
				var b = rects[j];
				var overlapX = Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X);
				var overlapY = Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y);
				Assert.IsFalse(overlapX > 0.001 && overlapY > 0.001, $"{i} and {j} overlap");
			}

		Assert.HasCount(0, Treemap.Layout([], 100, 100));
	}

	[TestMethod]
	public void FindsDuplicatesByContent()
	{
		using var folder = new TempFolder();
		var sub = Directory.CreateDirectory(Path.Combine(folder.Path, "sub")).FullName;
		var big = new byte[300_000];
		new Random(1).NextBytes(big);
		var bigOther = (byte[])big.Clone();
		bigOther[150_000] ^= 0xFF; // Same size, start and end, different middle.

		File.WriteAllBytes(Path.Combine(folder.Path, "photo.jpg"), big);
		File.WriteAllBytes(Path.Combine(sub, "photo (copie).jpg"), big);
		File.WriteAllBytes(Path.Combine(sub, "other.jpg"), bigOther);
		folder.File("a.txt", "bonjour");
		folder.File("b.txt", "bonjour");
		folder.File("c.txt", "bonsoir");
		folder.File("empty1.txt", "");
		folder.File("empty2.txt", "");

		var groups = DuplicateFinder.Find([folder.Path, sub]);
		Assert.HasCount(2, groups);
		Assert.AreEqual(300_000L, groups[0].Wasted);
		CollectionAssert.AreEquivalent(new[] { "photo.jpg", "photo (copie).jpg" }, groups[0].Files.Select(file => Path.GetFileName(file.Path)).ToArray());
		CollectionAssert.AreEquivalent(new[] { "a.txt", "b.txt" }, groups[1].Files.Select(file => Path.GetFileName(file.Path)).ToArray());

		Assert.HasCount(1, DuplicateFinder.Find([folder.Path], minSize: 1000));
	}

	[TestMethod]
	public void SelectsCopiesToRemove()
	{
		var now = DateTime.UtcNow;
		var group = new DuplicateGroup(10, "h", [new("C:\\old.txt", now.AddDays(-2)), new("C:\\new.txt", now), new("C:\\mid.txt", now.AddDays(-1))]);
		CollectionAssert.AreEquivalent(new[] { "C:\\old.txt", "C:\\mid.txt" }, DuplicateFinder.SelectExtraCopies([group], keepNewest: true).ToArray());
		CollectionAssert.AreEquivalent(new[] { "C:\\new.txt", "C:\\mid.txt" }, DuplicateFinder.SelectExtraCopies([group], keepNewest: false).ToArray());
	}
}
