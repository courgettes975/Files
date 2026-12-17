// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.IO.Compression;
using System.Text;

namespace Nexus.Search.Tests;

[TestClass]
public sealed class ExtractedTextTests
{
	private static byte[] Pdf(string content, bool compress, string? cmap = null)
	{
		var latin1 = Encoding.Latin1;
		using var output = new MemoryStream();
		void Write(string text) => output.Write(latin1.GetBytes(text));

		Write("%PDF-1.4\n1 0 obj\n<< /Type /Catalog >>\nendobj\n");
		if (cmap is not null)
		{
			var cmapBytes = latin1.GetBytes(cmap);
			Write($"2 0 obj\n<< /Length {cmapBytes.Length} >>\nstream\n");
			output.Write(cmapBytes);
			Write("\nendstream\nendobj\n");
		}

		var data = latin1.GetBytes(content);
		if (compress)
		{
			using var packed = new MemoryStream();
			using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, true))
				zlib.Write(data);
			data = packed.ToArray();
		}

		Write($"3 0 obj\n<< /Length {data.Length}{(compress ? " /Filter /FlateDecode" : string.Empty)} >>\nstream\n");
		output.Write(data);
		Write("\nendstream\nendobj\ntrailer\n<< /Root 1 0 R >>\n%%EOF\n");
		return output.ToArray();
	}

	[TestMethod]
	public void ReadsPlainAndCompressedPdfText()
	{
		const string content = "BT /F1 12 Tf 72 700 Td (Rapport annuel) Tj [(du ) -50 (com) 10 (ite)] TJ ET";
		Assert.Contains("Rapport annuel", PdfText.Extract(Pdf(content, false)));
		Assert.Contains("du comite", PdfText.Extract(Pdf(content, true)));
	}

	[TestMethod]
	public void ReadsPdfTextThroughToUnicodeMap()
	{
		const string cmap = "/CIDInit /ProcSet findresource begin\nbegincmap\n1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n2 beginbfchar\n<0001> <00E9>\n<0002> <0074>\nendbfchar\n1 beginbfrange\n<0003> <0004> <0061>\nendbfrange\nendcmap\n";
		var text = PdfText.Extract(Pdf("BT /F1 12 Tf <0001000200030004> Tj ET", true, cmap));
		Assert.Contains("\u00e9tab", text);
	}

	[TestMethod]
	public void ReadsRtfAndBinaryOffice()
	{
		var rtf = LegacyText.FromRtf(@"{\rtf1\ansi{\fonttbl{\f0 Arial;}}\f0 Proc\'e8s-verbal du comit\u233? final\par}");
		Assert.Contains("Procès-verbal du comité final", rtf);
		Assert.DoesNotContain("Arial", rtf);

		var bytes = new List<byte> { 0xD0, 0xCF, 0x11, 0xE0, 0, 1, 2 };
		bytes.AddRange(Encoding.Unicode.GetBytes("Facture fournisseur"));
		bytes.AddRange(new byte[] { 0, 0, 3, 4 });
		bytes.AddRange(Encoding.Latin1.GetBytes("Montant total"));
		bytes.Add(0);
		var office = LegacyText.FromBinaryOffice(bytes.ToArray());
		Assert.Contains("Facture fournisseur", office);
		Assert.Contains("Montant total", office);
	}
}
