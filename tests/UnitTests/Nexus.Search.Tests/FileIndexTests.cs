// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Search.Tests;

[TestClass]
public sealed class FileIndexTests
{
	[TestMethod]
	public async Task FindsAndRanksNames()
	{
		using var folder = new TempFolder();
		folder.File("Documents/Facture 2026.pdf");
		folder.File("Documents/ancienne_facture.pdf");
		folder.File("Documents/Préfacture.txt");
		folder.File("Documents/facture.txt");
		folder.File("Photos/Été/plage.jpg");
		folder.File("Projet/.git/config");
		folder.File("Projet/node_modules/facture.js");

		using var index = new FileIndex(null);
		await index.RebuildAsync([folder.Path]);

		var names = index.Search(SearchQuery.Parse("facture")).Select(item => item.Name).ToList();
		CollectionAssert.AreEqual(new[] { "facture.txt", "Facture 2026.pdf", "ancienne_facture.pdf", "Préfacture.txt" }, names);

		Assert.AreEqual("plage.jpg", index.Search(SearchQuery.Parse("ete\\ plage")).Single().Name);
		Assert.AreEqual("Été", index.Search(SearchQuery.Parse("ete type:folder")).Single().Name);
		CollectionAssert.AreEquivalent(new[] { "Facture 2026.pdf", "ancienne_facture.pdf" }, index.Search(SearchQuery.Parse("fact *.pdf")).Select(i => i.Name).ToArray());
		Assert.IsEmpty(index.Search(SearchQuery.Parse("config")));
	}

	[TestMethod]
	public async Task SavesAndLoads()
	{
		using var folder = new TempFolder();
		folder.File("a/rapport.docx", "x");
		var indexFile = Path.Combine(folder.Path, "index", "index.bin");

		using (var index = new FileIndex(indexFile))
		{
			await index.RebuildAsync([Path.Combine(folder.Path, "a")]);
			index.Save();
		}

		using var loaded = new FileIndex(indexFile);
		Assert.IsTrue(loaded.Load());
		Assert.AreEqual(1, loaded.Count);
		Assert.HasCount(1, loaded.Roots);
		var item = loaded.Search(SearchQuery.Parse("rapport")).Single();
		Assert.AreEqual(Path.Combine(folder.Path, "a", "rapport.docx"), item.Path);
		Assert.AreEqual(1L, item.Size);
		Assert.IsNotNull(loaded.LastBuiltUtc);
	}

	[TestMethod]
	public void DamagedFileIsIgnored()
	{
		using var folder = new TempFolder();
		var indexFile = folder.File("index.bin", "garbage");
		Assert.IsFalse(new FileIndex(indexFile).Load());
	}

	[TestMethod]
	public async Task FollowsChanges()
	{
		using var folder = new TempFolder();
		folder.File("start.txt");
		using var index = new FileIndex(null);
		await index.RebuildAsync([folder.Path]);

		var created = folder.File("nouveau devis.txt");
		await WaitForAsync(() => index.Search(SearchQuery.Parse("devis")).Count == 1);

		File.Move(created, Path.Combine(folder.Path, "devis signé.txt"));
		await WaitForAsync(() => index.Search(SearchQuery.Parse("devis")).SingleOrDefault()?.Name == "devis signé.txt");

		Directory.CreateDirectory(Path.Combine(folder.Path, "Archive"));
		folder.File("Archive/vieux.txt");
		await WaitForAsync(() => index.Search(SearchQuery.Parse("vieux")).Count == 1);

		Directory.Delete(Path.Combine(folder.Path, "Archive"), recursive: true);
		await WaitForAsync(() => index.Search(SearchQuery.Parse("vieux")).Count == 0 && index.Search(SearchQuery.Parse("archive")).Count == 0);
	}

	private static async Task WaitForAsync(Func<bool> condition)
	{
		for (var i = 0; i < 100 && !condition(); i++)
			await Task.Delay(50);

		Assert.IsTrue(condition());
	}
}
