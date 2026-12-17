// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.IO.Compression;

namespace Nexus.Search.Tests;

[TestClass]
public sealed class ContentSearchTests
{
	[TestMethod]
	public async Task FindsPhraseInTextAndDocuments()
	{
		using var folder = new TempFolder();
		folder.File("notes.txt", "ligne un\nLa Réunion du comité est jeudi\nfin");
		folder.File("autre.md", "rien ici");
		folder.File("image.png", "reunion du comite");
		File.WriteAllBytes(Path.Combine(folder.Path, "binaire.log"), [65, 0, 66]);

		var docx = Path.Combine(folder.Path, "compte rendu.docx");
		using (var zip = ZipFile.Open(docx, ZipArchiveMode.Create))
		{
			using var writer = new StreamWriter(zip.CreateEntry("word/document.xml").Open());
			writer.Write("""<w:document xmlns:w="w"><w:body><w:p><w:r><w:t>Ordre du jour : réunion</w:t></w:r><w:r><w:t xml:space="preserve"> du comité</w:t></w:r></w:p></w:body></w:document>""");
		}

		using var index = new FileIndex(null);
		await index.RebuildAsync([folder.Path]);
		var files = index.FilesMatchingFilters(SearchQuery.Parse(string.Empty));

		var matches = new List<ContentMatch>();
		await foreach (var match in ContentSearch.SearchAsync(files, "reunion du comite"))
			matches.Add(match);

		CollectionAssert.AreEquivalent(new[] { "notes.txt", "compte rendu.docx" }, matches.Select(m => m.Item.Name).ToArray());
		var notes = matches.Single(m => m.Item.Name == "notes.txt");
		Assert.AreEqual(2, notes.LineNumber);
		Assert.Contains("Réunion du comité", notes.Excerpt);
		Assert.Contains("réunion du comité", matches.Single(m => m.LineNumber == 0).Excerpt);
	}

	[TestMethod]
	public async Task StopsAtMaxResults()
	{
		using var folder = new TempFolder();
		for (var i = 0; i < 20; i++)
			folder.File($"f{i}.txt", "mot");

		using var index = new FileIndex(null);
		await index.RebuildAsync([folder.Path]);

		var count = 0;
		await foreach (var _ in ContentSearch.SearchAsync(index.FilesMatchingFilters(SearchQuery.Parse("*.txt")), "mot", maxResults: 5))
			count++;

		Assert.AreEqual(5, count);
	}
}
