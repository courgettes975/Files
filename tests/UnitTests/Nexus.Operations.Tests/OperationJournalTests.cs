// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Operations.Tests;

[TestClass]
public sealed class OperationJournalTests
{
	[TestMethod]
	public void KeepsEntriesAndUndoMarksAcrossLoads()
	{
		using var folder = new TempFolder();
		var path = Path.Combine(folder.Path, "journal", "journal.jsonl");

		var journal = new OperationJournal(path);
		var first = new JournalEntry { Kind = JournalKind.Copy, Sources = [new("C:\\a.txt", false)], Destinations = [new("D:\\a.txt", false)] };
		var second = new JournalEntry { Kind = JournalKind.Rename, Sources = [new("C:\\b.txt", false)], Destinations = [new("C:\\c.txt", false)], TimeUtc = DateTime.UtcNow.AddSeconds(1) };
		journal.Add(first);
		journal.Add(second);
		journal.MarkUndone(first.Id);

		var reloaded = new OperationJournal(path);
		reloaded.Load();
		Assert.HasCount(2, reloaded.Entries);
		Assert.AreEqual(second.Id, reloaded.Entries[0].Id);
		Assert.IsTrue(reloaded.Entries[1].IsUndone);
		Assert.AreEqual(JournalKind.Copy, reloaded.Entries[1].Kind);
		Assert.AreEqual("D:\\a.txt", reloaded.Entries[1].Destinations[0].Path);

		// The undo mark was appended, then folded into one line on load.
		Assert.HasCount(2, File.ReadAllLines(path));
	}

	[TestMethod]
	public void SkipsBrokenLinesAndPrunes()
	{
		using var folder = new TempFolder();
		var path = Path.Combine(folder.Path, "journal.jsonl");
		var journal = new OperationJournal(path, maxEntries: 3);
		for (var i = 0; i < 5; i++)
			journal.Add(new JournalEntry { Kind = JournalKind.Create, Sources = [new($"C:\\{i}", true)], TimeUtc = DateTime.UtcNow.AddSeconds(i) });

		File.AppendAllText(path, "{ not json\n");
		File.AppendAllText(path, "{\"Kind\":\"Delete\",\"TimeUtc\":\"2000-01-01T00:00:00Z\"}\n");

		var reloaded = new OperationJournal(path, maxEntries: 3);
		reloaded.Load();
		CollectionAssert.AreEqual(new[] { "C:\\4", "C:\\3", "C:\\2" }, reloaded.Entries.Select(entry => entry.Sources[0].Path).ToArray());
	}

	[TestMethod]
	public void ChecksWhetherUndoIsPossible()
	{
		var onDisk = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "C:\\new.txt", "D:\\copy.txt" };
		bool Exists(string path) => onDisk.Contains(path);

		var rename = new JournalEntry { Kind = JournalKind.Rename, Sources = [new("C:\\old.txt", false)], Destinations = [new("C:\\new.txt", false)] };
		Assert.AreEqual(UndoAvailability.Available, JournalUndo.Check(rename, Exists));

		onDisk.Add("C:\\old.txt");
		Assert.AreEqual(UndoAvailability.PathTaken, JournalUndo.Check(rename, Exists));

		var caseOnly = new JournalEntry { Kind = JournalKind.Rename, Sources = [new("C:\\NEW.txt", false)], Destinations = [new("C:\\new.txt", false)] };
		Assert.AreEqual(UndoAvailability.Available, JournalUndo.Check(caseOnly, Exists));

		var copy = new JournalEntry { Kind = JournalKind.Copy, Sources = [new("C:\\x.txt", false)], Destinations = [new("D:\\copy.txt", false)] };
		Assert.AreEqual(UndoAvailability.Available, JournalUndo.Check(copy, Exists));
		Assert.AreEqual(UndoAvailability.AlreadyUndone, JournalUndo.Check(copy with { UndoneUtc = DateTime.UtcNow }, Exists));

		var move = new JournalEntry { Kind = JournalKind.Move, Sources = [new("C:\\m.txt", false)], Destinations = [new("D:\\gone.txt", false)] };
		Assert.AreEqual(UndoAvailability.ItemsMissing, JournalUndo.Check(move, Exists));

		var create = new JournalEntry { Kind = JournalKind.Create, Sources = [new("C:\\new.txt", false)] };
		Assert.AreEqual(UndoAvailability.Available, JournalUndo.Check(create, Exists));

		Assert.AreEqual(UndoAvailability.NotUndoable, JournalUndo.Check(new JournalEntry { Kind = JournalKind.Delete, Sources = [new("C:\\new.txt", false)] }, Exists));
	}

	[TestMethod]
	public void MatchesNamesWithoutAccents()
	{
		var entry = new JournalEntry { Kind = JournalKind.Move, Sources = [new("C:\\Docs\\Été 2026.pdf", false)], Destinations = [new("D:\\Archives\\Été 2026.pdf", false)] };
		Assert.IsTrue(JournalUndo.Matches(entry, "ete archives"));
		Assert.IsTrue(JournalUndo.Matches(entry, ""));
		Assert.IsFalse(JournalUndo.Matches(entry, "hiver"));
	}
}
