// Copyright (c) NEXUS
// Licensed under the MIT License.

using Nexus.Search.Notes;

namespace Nexus.Search.Tests;

[TestClass]
public sealed class NoteIndexTests
{
	private static string P(params string[] parts)
		=> System.IO.Path.Combine(parts);

	[TestMethod]
	public void SavesReloadsAndRemovesNotes()
	{
		using var folder = new TempFolder();
		var file = P(folder.Path, "notes.json");
		var index = new NoteIndex(file);
		index.Set(P("C:", "a.txt"), "  Devis client  ");
		index.Set(P("C:", "b.txt"), "x");
		index.Set(P("C:", "b.txt"), " ");

		var reloaded = new NoteIndex(file);
		Assert.AreEqual(1, reloaded.Notes.Count);
		Assert.AreEqual("Devis client", reloaded.Get(P("C:", "A.TXT")));
	}

	[TestMethod]
	public void FollowsRenamedFoldersAndPrunesMissingItems()
	{
		using var folder = new TempFolder();
		var index = new NoteIndex(P(folder.Path, "notes.json"));
		index.Set(P("root", "old", "a.txt"), "a");
		index.Set(P("root", "old"), "folder");
		index.Set(P("root", "older", "b.txt"), "b");

		index.Move(P("root", "old"), P("root", "new"));

		Assert.AreEqual("a", index.Get(P("root", "new", "a.txt")));
		Assert.AreEqual("folder", index.Get(P("root", "new")));
		Assert.AreEqual("b", index.Get(P("root", "older", "b.txt")));

		Assert.AreEqual(2, index.Prune(path => path.Contains("older", StringComparison.Ordinal)));
		Assert.AreEqual(1, index.Notes.Count);
	}

	[TestMethod]
	public void FiltersByTagsTextAndFolder()
	{
		var tagged = new List<(string, IReadOnlyList<string>)>
		{
			(P("w", "plan.dwg"), ["red", "blue"]),
			(P("w", "photo.jpg"), ["red"]),
			(P("x", "other.txt"), ["blue"]),
		};
		var notes = new[]
		{
			new FileNote(P("w", "photo.jpg"), "Chantier Pessac, façade", DateTime.UtcNow),
			new FileNote(P("x", "memo.txt"), "rappel", DateTime.UtcNow),
		};

		Assert.AreEqual(2, NoteIndex.Filter(tagged, notes, [], "", P("w")).Count);
		CollectionAssert.AreEqual(
			new[] { P("w", "plan.dwg") },
			NoteIndex.Filter(tagged, notes, ["red", "blue"], "", null).Select(i => i.Path).ToArray());
		CollectionAssert.AreEqual(
			new[] { P("w", "photo.jpg") },
			NoteIndex.Filter(tagged, notes, [], "FACADE", null).Select(i => i.Path).ToArray());
		Assert.AreEqual("rappel", NoteIndex.Filter(tagged, notes, [], "memo", null).Single().Note);
		Assert.AreEqual(4, NoteIndex.Filter(tagged, notes, [], "", null).Count);
	}
}
