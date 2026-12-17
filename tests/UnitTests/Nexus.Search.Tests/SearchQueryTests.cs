// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Search.Tests;

[TestClass]
public sealed class SearchQueryTests
{
	[TestMethod]
	public void FoldsCaseAndAccents()
	{
		Assert.AreEqual("ete deja", SearchText.Fold("Été DÉJÀ"));
		Assert.AreEqual("plain", SearchText.Fold("plain"));
	}

	[TestMethod]
	public void ParsesWordsAndFilters()
	{
		var query = SearchQuery.Parse("  Facture  ext:PDF,docx *.txt type:file Clients\\2026 ");
		CollectionAssert.AreEqual(new[] { "facture" }, query.Words.ToArray());
		CollectionAssert.AreEquivalent(new[] { ".pdf", ".docx", ".txt" }, query.Extensions.ToArray());
		CollectionAssert.AreEqual(new[] { "clients\\2026" }, query.PathWords.ToArray());
		Assert.IsFalse(query.FoldersOnly);
		Assert.AreEqual("facture", query.Phrase);
	}

	[TestMethod]
	public void EmptyQuery()
	{
		Assert.IsTrue(SearchQuery.Parse("   ").IsEmpty);
		Assert.IsFalse(SearchQuery.Parse("type:dossier").IsEmpty);
	}
}
