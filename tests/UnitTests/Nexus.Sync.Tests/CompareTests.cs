// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nexus.Sync.Compare;

namespace Nexus.Sync.Tests;

[TestClass]
public sealed class CompareTests
{
	private string _root = string.Empty;

	[TestInitialize]
	public void Setup()
	{
		_root = Path.Combine(Path.GetTempPath(), "nexus-compare-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(_root);
	}

	[TestCleanup]
	public void Cleanup()
		=> Directory.Delete(_root, true);

	private string Write(string relative, string content, DateTime? date = null)
	{
		var path = Path.Combine(_root, relative);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, content);
		File.SetLastWriteTimeUtc(path, date ?? new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc));
		return path;
	}

	[TestMethod]
	public void FindsEveryKindOfDifference()
	{
		var old = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
		var recent = old.AddHours(1);
		Write("a/same.txt", "x");
		Write("b/same.txt", "x");
		Write("a/only-left.txt", "x");
		Write("b/only-right.txt", "x");
		Write("a/newer.txt", "new", recent);
		Write("b/newer.txt", "old", old);
		Write("a/sub/older.txt", "old", old);
		Write("b/sub/older.txt", "new!", recent);
		Write("a/content.txt", "abc");
		Write("b/content.txt", "abd");
		Write("a/clash", "file");
		Directory.CreateDirectory(Path.Combine(_root, "b", "clash"));

		var result = FolderComparer.Compare(Path.Combine(_root, "a"), Path.Combine(_root, "b"), new() { CompareContent = true });
		var byPath = result.ToDictionary(e => e.RelativePath.Replace('\\', '/'), e => e.Status);

		Assert.AreEqual(CompareStatus.Same, byPath["same.txt"]);
		Assert.AreEqual(CompareStatus.LeftOnly, byPath["only-left.txt"]);
		Assert.AreEqual(CompareStatus.RightOnly, byPath["only-right.txt"]);
		Assert.AreEqual(CompareStatus.LeftNewer, byPath["newer.txt"]);
		Assert.AreEqual(CompareStatus.RightNewer, byPath["sub/older.txt"]);
		Assert.AreEqual(CompareStatus.Different, byPath["content.txt"]);
		Assert.AreEqual(CompareStatus.TypeMismatch, byPath["clash"]);
		Assert.AreEqual(CompareStatus.Same, byPath["sub"]);
	}

	[TestMethod]
	public void WithoutContentCheckTrustsSizeAndDate()
	{
		Write("a/f.txt", "abc");
		Write("b/f.txt", "abd");

		var result = FolderComparer.Compare(Path.Combine(_root, "a"), Path.Combine(_root, "b"), new() { IncludeSame = false });

		Assert.AreEqual(0, result.Count);
	}

	[TestMethod]
	public void SameContentWithOtherDateIsSame()
	{
		Write("a/f.txt", "abc", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
		Write("b/f.txt", "abc", new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc));

		var result = FolderComparer.Compare(Path.Combine(_root, "a"), Path.Combine(_root, "b"), new() { CompareContent = true });

		Assert.AreEqual(CompareStatus.Same, result.Single().Status);
	}

	[TestMethod]
	public void DiffOfIdenticalTextIsAllEqual()
	{
		string[] lines = ["a", "b", "c"];

		var diff = TextDiff.Compute(lines, lines);

		Assert.IsTrue(diff.All(l => l.Kind == DiffKind.Equal));
		Assert.AreEqual(3, diff.Count);
	}

	[TestMethod]
	public void DiffFindsInsertionsAndDeletions()
	{
		string[] left = ["un", "deux", "trois", "quatre", "cinq"];
		string[] right = ["un", "trois", "trois bis", "quatre", "six"];

		var diff = TextDiff.Compute(left, right);

		var text = string.Join("|", diff.Select(l => (l.Kind switch { DiffKind.Equal => " ", DiffKind.Removed => "-", _ => "+" }) + l.Text));
		Assert.AreEqual(" un|-deux| trois|+trois bis| quatre|-cinq|+six", text);
		AssertRebuilds(left, right, diff);
	}

	[TestMethod]
	public void DiffRebuildsBothSidesOnRandomInput()
	{
		var random = new Random(42);
		for (var round = 0; round < 200; round++)
		{
			var left = Enumerable.Range(0, random.Next(0, 40)).Select(_ => ((char)('a' + random.Next(5))).ToString()).ToArray();
			var right = Enumerable.Range(0, random.Next(0, 40)).Select(_ => ((char)('a' + random.Next(5))).ToString()).ToArray();

			AssertRebuilds(left, right, TextDiff.Compute(left, right));
		}
	}

	[TestMethod]
	public void IgnoresWhitespaceWhenAsked()
	{
		var diff = TextDiff.Compute(["a  b", "c"], ["a b ", "c"], ignoreWhitespace: true);

		Assert.IsTrue(diff.All(l => l.Kind == DiffKind.Equal));
	}

	[TestMethod]
	public void SideBySidePairsChanges()
	{
		var rows = TextDiff.ToSideBySide(TextDiff.Compute(["a", "b", "c", "d"], ["a", "B", "c", "d", "e"]));

		Assert.AreEqual(5, rows.Count);
		Assert.AreEqual(("b", "B"), (rows[1].LeftText, rows[1].RightText));
		Assert.AreEqual(DiffKind.Removed, rows[1].LeftKind);
		Assert.AreEqual(DiffKind.Added, rows[1].RightKind);
		Assert.IsNull(rows[4].LeftText);
		Assert.AreEqual(5, rows[4].RightNumber);
		Assert.AreEqual(2, rows.Count(r => r.IsChange));
	}

	[TestMethod]
	public void SplitsAnyLineEnding()
		=> CollectionAssert.AreEqual(new[] { "a", "b", "c" }, TextDiff.SplitLines("a\r\nb\nc\n"));

	private static void AssertRebuilds(string[] left, string[] right, IReadOnlyList<DiffLine> diff)
	{
		CollectionAssert.AreEqual(left, diff.Where(l => l.Kind != DiffKind.Added).Select(l => l.Text).ToArray());
		CollectionAssert.AreEqual(right, diff.Where(l => l.Kind != DiffKind.Removed).Select(l => l.Text).ToArray());
		CollectionAssert.AreEqual(Enumerable.Range(1, left.Length).ToArray(), diff.Where(l => l.Kind != DiffKind.Added).Select(l => l.LeftNumber).ToArray());
		CollectionAssert.AreEqual(Enumerable.Range(1, right.Length).ToArray(), diff.Where(l => l.Kind != DiffKind.Removed).Select(l => l.RightNumber).ToArray());
	}
}
