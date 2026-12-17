// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Automation.Tests;

[TestClass]
public sealed class RuleTests
{
	[TestMethod]
	public async Task MovesMatchingFilesWithoutOverwriting()
	{
		using var folder = new TempFolder();
		folder.File("Telechargements/facture-12.pdf", "a");
		folder.File("Telechargements/photo.jpg", "b");
		folder.File("Telechargements/film.mp4.crdownload", "c");
		folder.File("Factures/facture-12.pdf", "existing");

		var rule = new AutomationRule
		{
			Name = "Factures",
			Folder = Path.Combine(folder.Path, "Telechargements"),
			Patterns = "facture*.pdf; *.crdownload",
			Action = RuleAction.Move,
			Destination = Path.Combine(folder.Path, "Factures"),
		};

		using var engine = new AutomationEngine();
		var events = new List<AutomationEvent>();
		engine.Applied += (_, e) => events.Add(e);
		Assert.AreEqual(1, await engine.RunNowAsync(rule));

		Assert.IsTrue(folder.Exists("Factures/facture-12 (2).pdf"));
		Assert.AreEqual("existing", File.ReadAllText(Path.Combine(folder.Path, "Factures", "facture-12.pdf")));
		Assert.IsTrue(folder.Exists("Telechargements/photo.jpg"));
		Assert.IsTrue(folder.Exists("Telechargements/film.mp4.crdownload"));
		Assert.HasCount(1, events);
		Assert.IsFalse(events[0].Failed);
	}

	[TestMethod]
	public async Task SortsByTypeAndDateOnlyOnce()
	{
		using var folder = new TempFolder();
		folder.File("photo.JPG");
		folder.File("note.pdf");
		folder.File("data.xyz");

		var byType = new AutomationRule { Folder = folder.Path, IncludeSubfolders = true, Action = RuleAction.SortByType };
		using var engine = new AutomationEngine();
		Assert.AreEqual(3, await engine.RunNowAsync(byType));
		Assert.IsTrue(folder.Exists("Images/photo.JPG"));
		Assert.IsTrue(folder.Exists("PDF/note.pdf"));
		Assert.IsTrue(folder.Exists("XYZ/data.xyz"));

		// Sorted files are inside the sort folders: nothing to do the second time.
		Assert.AreEqual(0, await engine.RunNowAsync(byType));

		using var dated = new TempFolder();
		dated.File("old.txt", modified: new DateTime(2024, 3, 5));
		var byDate = new AutomationRule { Folder = dated.Path, Action = RuleAction.SortByDate };
		Assert.AreEqual(1, await engine.RunNowAsync(byDate));
		Assert.IsTrue(dated.Exists(Path.Combine("2024", "03", "old.txt")));
	}

	[TestMethod]
	public async Task RenamesOnceAndCopies()
	{
		using var folder = new TempFolder();
		folder.File("scan.png", modified: new DateTime(2026, 12, 1, 10, 0, 0));
		var rename = new AutomationRule { Folder = folder.Path, Action = RuleAction.Rename, RenamePattern = "{date:yyyy-MM-dd} {name}" };

		using var engine = new AutomationEngine();
		Assert.AreEqual(1, await engine.RunNowAsync(rename));
		Assert.IsTrue(folder.Exists("2026-12-01 scan.png"));
		Assert.AreEqual(0, await engine.RunNowAsync(rename));

		var copy = new AutomationRule { Folder = folder.Path, Action = RuleAction.Copy, Destination = Path.Combine(folder.Path, "Sauvegarde"), Patterns = "*.png" };
		Assert.AreEqual(1, await engine.RunNowAsync(copy));
		Assert.IsTrue(folder.Exists("2026-12-01 scan.png"));
		Assert.IsTrue(folder.Exists("Sauvegarde/2026-12-01 scan.png"));
	}

	[TestMethod]
	public void ChecksSizeAgeAndPatterns()
	{
		using var folder = new TempFolder();
		var small = new FileInfo(folder.File("small.log", "1", DateTime.Now.AddDays(-40)));
		var recent = new FileInfo(folder.File("recent.log", new string('x', 100)));

		var rule = new AutomationRule { Folder = folder.Path, Patterns = "*.log", MinSize = 10, Action = RuleAction.Recycle };
		Assert.IsFalse(RuleMatcher.Matches(rule, small, DateTime.UtcNow));
		Assert.IsTrue(RuleMatcher.Matches(rule, recent, DateTime.UtcNow));

		var old = rule with { MinSize = 0, OlderThanDays = 30 };
		Assert.IsTrue(RuleMatcher.Matches(old, small, DateTime.UtcNow));
		Assert.IsFalse(RuleMatcher.Matches(old, recent, DateTime.UtcNow));

		Assert.IsTrue(RuleMatcher.WildcardMatch("IMG_????.jpg", "img_0042.JPG"));
		Assert.IsFalse(RuleMatcher.WildcardMatch("IMG_????.jpg", "img_42.jpg"));
		Assert.AreEqual("Archives", RuleMatcher.TypeFolderOf(".7z"));
	}

	[TestMethod]
	public async Task WatchesTheFolder()
	{
		using var folder = new TempFolder();
		var rule = new AutomationRule { Folder = folder.Path, Patterns = "*.pdf", Action = RuleAction.Move, Destination = Path.Combine(folder.Path, "PDF") };
		using var engine = new AutomationEngine { SettleTime = TimeSpan.FromMilliseconds(200) };
		var done = new TaskCompletionSource<AutomationEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
		engine.Applied += (_, e) => done.TrySetResult(e);
		engine.SetRules([rule]);

		folder.File("arrive.pdf", "contenu");
		var applied = await done.Task.WaitAsync(TimeSpan.FromSeconds(15));
		Assert.IsFalse(applied.Failed);
		Assert.IsTrue(folder.Exists("PDF/arrive.pdf"));
	}

	[TestMethod]
	public void SavesAndLoadsRules()
	{
		using var folder = new TempFolder();
		var store = new RuleStore(Path.Combine(folder.Path, "cfg"));
		Assert.HasCount(0, store.Load());
		var rule = new AutomationRule { Name = "Photos", Folder = "C:\\Images", Action = RuleAction.SortByDate, OlderThanDays = 3 };
		store.Save([rule]);
		var loaded = store.Load();
		Assert.HasCount(1, loaded);
		Assert.AreEqual(rule, loaded[0]);
	}
}
