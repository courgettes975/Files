// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Operations.Tests;

[TestClass]
public sealed class RenameExecutorTests
{
	[TestMethod]
	public void ShiftsNumbersAndUndoes()
	{
		using var folder = new TempFolder();
		var paths = new[] { folder.File("1.txt", "un"), folder.File("2.txt", "deux"), folder.File("3.txt", "trois") };

		var plan = RenamePlanner.Plan(paths, new RenameOptions { Pattern = "{n}", CounterStart = 2 });
		Assert.IsTrue(plan.All(item => item.Status == RenameStatus.Ready));

		var steps = RenameExecutor.Apply(plan);
		Assert.HasCount(3, steps);
		CollectionAssert.AreEqual(new[] { "2.txt", "3.txt", "4.txt" }, folder.Names());
		Assert.AreEqual("un", File.ReadAllText(Path.Combine(folder.Path, "2.txt")));

		RenameExecutor.Undo(steps);
		CollectionAssert.AreEqual(new[] { "1.txt", "2.txt", "3.txt" }, folder.Names());
		Assert.AreEqual("un", File.ReadAllText(Path.Combine(folder.Path, "1.txt")));
	}

	[TestMethod]
	public void ChangesOnlyTheCase()
	{
		using var folder = new TempFolder();
		var a = folder.File("photo.jpg");
		var steps = RenameExecutor.Apply(RenamePlanner.Plan([a], new RenameOptions { Case = RenameCase.Upper }));
		Assert.HasCount(1, steps);
		CollectionAssert.AreEqual(new[] { "PHOTO.jpg" }, folder.Names());
	}

	[TestMethod]
	public void SkipsItemsThatAreNotReady()
	{
		using var folder = new TempFolder();
		var a = folder.File("a.txt");
		folder.File("b.txt");
		var plan = RenamePlanner.Plan([a], new RenameOptions { Pattern = "b" });
		Assert.IsEmpty(RenameExecutor.Apply(plan));
		CollectionAssert.AreEqual(new[] { "a.txt", "b.txt" }, folder.Names());
	}

	[TestMethod]
	public void RollsBackWhenATargetAppears()
	{
		using var folder = new TempFolder();
		var a = folder.File("a.txt");
		var b = folder.File("b.txt");
		var plan = RenamePlanner.Plan([a, b], new RenameOptions { Pattern = "{name}2" });

		// Someone creates the target after the preview.
		folder.File("b2.txt");
		Assert.ThrowsExactly<IOException>(() => RenameExecutor.Apply(plan));
		CollectionAssert.AreEqual(new[] { "a.txt", "b.txt", "b2.txt" }, folder.Names());
	}
}
