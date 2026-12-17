// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Globalization;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;
using System.Xml;

namespace Nexus.Search.Index;

/// <param name="LineNumber">1-based line, or 0 for documents read as a whole (Word, OpenDocument...).</param>
/// <param name="Excerpt">Text around the first match.</param>
public sealed record ContentMatch(IndexedItem Item, int LineNumber, string Excerpt);

/// <summary>
/// Looks for a phrase inside text files and office documents, ignoring case and accents.
/// </summary>
public static class ContentSearch
{
	/// <summary>Largest file read, in bytes.</summary>
	public const long MaxFileSize = 20 * 1024 * 1024;

	private const int ExcerptLength = 160;
	private const CompareOptions Options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

	private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
	{
		".txt", ".md", ".markdown", ".log", ".csv", ".tsv", ".json", ".xml", ".yaml", ".yml", ".ini", ".cfg", ".conf", ".toml",
		".html", ".htm", ".css", ".js", ".ts", ".tsx", ".jsx", ".cs", ".xaml", ".csproj", ".sln", ".slnx", ".props", ".targets",
		".py", ".ps1", ".psm1", ".bat", ".cmd", ".sh", ".c", ".h", ".cpp", ".hpp", ".java", ".kt", ".go", ".rs", ".php", ".rb",
		".sql", ".vb", ".lua", ".r", ".tex", ".srt", ".vtt", ".resw", ".resx", ".svg", ".gitignore", ".editorconfig",
	};

	private static readonly HashSet<string> DocumentExtensions = new(StringComparer.OrdinalIgnoreCase)
	{
		".docx", ".xlsx", ".pptx", ".odt", ".ods", ".odp",
	};

	/// <summary>Read as a whole by <see cref="PdfText"/> or <see cref="LegacyText"/>.</summary>
	private static readonly HashSet<string> ExtractedExtensions = new(StringComparer.OrdinalIgnoreCase)
	{
		".pdf", ".doc", ".xls", ".ppt", ".rtf",
	};

	public static bool CanSearch(IndexedItem item)
	{
		if (item.IsDirectory || item.Size > MaxFileSize)
			return false;

		var extension = Path.GetExtension(item.Name);
		return TextExtensions.Contains(extension) || DocumentExtensions.Contains(extension) || ExtractedExtensions.Contains(extension);
	}

	/// <summary>Returns the files that contain <paramref name="phrase"/>, as they are found.</summary>
	public static async IAsyncEnumerable<ContentMatch> SearchAsync(
		IEnumerable<IndexedItem> items,
		string phrase,
		int maxResults = 300,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		if (string.IsNullOrWhiteSpace(phrase))
			yield break;

		using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		var channel = Channel.CreateBounded<ContentMatch>(64);
		var producer = Task.Run(async () =>
		{
			try
			{
				await Parallel.ForEachAsync(
					items.Where(CanSearch),
					new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4), CancellationToken = stop.Token },
					async (item, token) =>
					{
						var match = Find(item, phrase, token);
						if (match is not null)
							await channel.Writer.WriteAsync(match, token).ConfigureAwait(false);
					}).ConfigureAwait(false);
			}
			catch (OperationCanceledException)
			{
			}
			finally
			{
				channel.Writer.TryComplete();
			}
		}, CancellationToken.None);

		var count = 0;
		await foreach (var match in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
		{
			yield return match;
			if (++count >= maxResults)
				break;
		}

		await stop.CancelAsync().ConfigureAwait(false);
		await producer.ConfigureAwait(false);
	}

	/// <summary>Checks one file; null when the phrase is not in it or the file cannot be read.</summary>
	public static ContentMatch? Find(IndexedItem item, string phrase, CancellationToken cancellationToken = default)
	{
		try
		{
			var extension = Path.GetExtension(item.Name);
			if (ExtractedExtensions.Contains(extension))
				return FindInExtracted(item, extension, phrase, cancellationToken);

			return DocumentExtensions.Contains(extension)
				? FindInDocument(item, phrase)
				: FindInText(item, phrase, cancellationToken);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or XmlException or DecoderFallbackException or ArgumentException or FormatException or OverflowException or IndexOutOfRangeException)
		{
			return null;
		}
	}

	private static ContentMatch? FindInText(IndexedItem item, string phrase, CancellationToken cancellationToken)
	{
		var compare = CultureInfo.InvariantCulture.CompareInfo;
		using var reader = new StreamReader(item.Path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
		var lineNumber = 0;
		string? line;
		while ((line = reader.ReadLine()) is not null)
		{
			lineNumber++;
			if ((lineNumber & 1023) == 0)
				cancellationToken.ThrowIfCancellationRequested();

			// Binary files contain zeros: stop there.
			if (line.Contains('\0'))
				return null;

			var position = compare.IndexOf(line, phrase, Options);
			if (position >= 0)
				return new ContentMatch(item, lineNumber, Excerpt(line, position, phrase.Length));
		}

		return null;
	}

	private static ContentMatch? FindInExtracted(IndexedItem item, string extension, string phrase, CancellationToken cancellationToken)
	{
		var text = extension.ToLowerInvariant() switch
		{
			".pdf" => PdfText.Extract(item.Path, cancellationToken),
			".rtf" => LegacyText.FromRtf(File.ReadAllText(item.Path, Encoding.Latin1)),
			_ => LegacyText.FromBinaryOffice(File.ReadAllBytes(item.Path)),
		};

		// Words split by a line break in the document still match.
		var flat = text.ReplaceLineEndings(" ");
		var position = CultureInfo.InvariantCulture.CompareInfo.IndexOf(flat, phrase, Options);
		return position >= 0 ? new ContentMatch(item, 0, Excerpt(flat, position, phrase.Length)) : null;
	}

	private static ContentMatch? FindInDocument(IndexedItem item, string phrase)
	{
		using var archive = ZipFile.OpenRead(item.Path);
		var parts = archive.Entries
			.Where(entry => IsTextPart(entry.FullName))
			.OrderBy(entry => entry.FullName, StringComparer.Ordinal);

		var compare = CultureInfo.InvariantCulture.CompareInfo;
		foreach (var part in parts)
		{
			using var stream = part.Open();
			var text = ReadXmlText(stream);
			var position = compare.IndexOf(text, phrase, Options);
			if (position >= 0)
				return new ContentMatch(item, 0, Excerpt(text, position, phrase.Length));
		}

		return null;
	}

	private static bool IsTextPart(string name)
		=> name is "word/document.xml" or "xl/sharedStrings.xml" or "content.xml"
			|| (name.StartsWith("ppt/slides/slide", StringComparison.Ordinal) && name.EndsWith(".xml", StringComparison.Ordinal));

	private static string ReadXmlText(Stream stream)
	{
		var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true };
		using var reader = XmlReader.Create(stream, settings);
		var builder = new StringBuilder();
		while (reader.Read())
		{
			if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace)
				builder.Append(reader.Value);
			else if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName is "p" or "si" or "h")
				builder.Append(' ');
		}

		return builder.ToString();
	}

	private static string Excerpt(string text, int position, int length)
	{
		var start = Math.Max(0, position - (ExcerptLength - length) / 2);
		var end = Math.Min(text.Length, start + ExcerptLength);
		start = Math.Max(0, end - ExcerptLength);
		var excerpt = text[start..end].Replace('\t', ' ').Trim();
		return (start > 0 ? "..." : string.Empty) + excerpt + (end < text.Length ? "..." : string.Empty);
	}
}
