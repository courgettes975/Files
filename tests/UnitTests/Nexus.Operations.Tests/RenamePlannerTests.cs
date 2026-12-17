// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Operations.Tests;

[TestClass]
public sealed class RenamePlannerTests
{
	[TestMethod]
	public void PatternWithCounterDatesAndParent()
	{
		using var folder = new TempFolder();
		var a = folder.File("IMG_001.JPG", modified: new DateTime(2026, 7, 14, 10, 0, 0));
		var b = folder.File("IMG_002.JPG", modified: new DateTime(2026, 7, 15, 10, 0, 0));

		var plan = RenamePlanner.Plan([a, b], new RenameOptions
		{
			Pattern = "Vacances {n:3} {date:yyyyMMdd} {exif}",
			CounterStart = 10,
			CounterStep = 5,
			LowerCaseExtension = true,
		}, path => path == a ? new DateTime(2026, 7, 1) : null);

		Assert.AreEqual("Vacances 010 20260714 2026-07-01.jpg", plan[0].NewName);
		Assert.AreEqual("Vacances 015 20260715 2026-07-15.jpg", plan[1].NewName);
		Assert.IsTrue(plan.All(item => item.Status == RenameStatus.Ready));

		var parent = Path.GetFileName(folder.Path);
		Assert.AreEqual(parent + ".JPG", RenamePlanner.Plan([a], new RenameOptions { Pattern = "{parent}" })[0].NewName);
	}

	[TestMethod]
	public void FindReplaceAndCase()
	{
		using var folder = new TempFolder();
		var a = folder.File("rapport FINAL v2.docx");

		Assert.AreEqual("rapport v3.docx", RenamePlanner.Plan([a], new RenameOptions { Find = "final v2", Replace = "v3" })[0].NewName.Replace("  ", " "));
		Assert.AreEqual("rapport FINAL v2.docx", RenamePlanner.Plan([a], new RenameOptions { Find = "final", Replace = "x", MatchCase = true })[0].NewName);
		Assert.AreEqual("rapport FINAL.docx", RenamePlanner.Plan([a], new RenameOptions { Find = @"\s+v\d+$", Replace = "", UseRegex = true })[0].NewName);
		Assert.AreEqual("rapport $1 v2.docx", RenamePlanner.Plan([a], new RenameOptions { Find = "FINAL", Replace = "$1" })[0].NewName);
		Assert.AreEqual("Rapport Final V2.docx", RenamePlanner.Plan([a], new RenameOptions { Case = RenameCase.Title })[0].NewName);
		Assert.AreEqual("Rapport final v2.docx", RenamePlanner.Plan([a], new RenameOptions { Case = RenameCase.Sentence })[0].NewName);
		Assert.AreEqual(RenameStatus.Unchanged, RenamePlanner.Plan([a], new RenameOptions())[0].Status);
	}

	[TestMethod]
	public void DetectsProblems()
	{
		using var folder = new TempFolder();
		var a = folder.File("a.txt");
		var b = folder.File("b.txt");
		folder.File("autre.txt");

		var duplicate = RenamePlanner.Plan([a, b], new RenameOptions { Pattern = "même" });
		Assert.IsTrue(duplicate.All(item => item.Status == RenameStatus.Duplicate));

		Assert.AreEqual(RenameStatus.Exists, RenamePlanner.Plan([a], new RenameOptions { Pattern = "autre" })[0].Status);
		Assert.AreEqual(RenameStatus.Invalid, RenamePlanner.Plan([a], new RenameOptions { Pattern = "a:b" })[0].Status);
		Assert.AreEqual(RenameStatus.Invalid, RenamePlanner.Plan([a], new RenameOptions { Pattern = "CON" })[0].Status);

		// Two items cannot end with the same name, even through a regular expression.
		var swap = RenamePlanner.Plan([a, b], new RenameOptions { Find = "^(a|b)$", Replace = "x", UseRegex = true });
		Assert.IsTrue(swap.All(item => item.Status == RenameStatus.Duplicate));
		Assert.Throws<ArgumentException>(() => RenamePlanner.Plan([a], new RenameOptions { Find = "(", UseRegex = true }));
	}

	[TestMethod]
	public void FoldersKeepTheirWholeName()
	{
		using var folder = new TempFolder();
		var sub = Path.Combine(folder.Path, "dossier.2026");
		Directory.CreateDirectory(sub);
		Assert.AreEqual("Copie dossier.2026", RenamePlanner.Plan([sub], new RenameOptions { Pattern = "Copie {name}" })[0].NewName);
	}
}
