// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Text;

namespace Nexus.Search.Index;

/// <summary>
/// Text of older formats, good enough to search: Office 97-2003 files (.doc, .xls, .ppt) and RTF.
/// </summary>
public static class LegacyText
{
	private const int MinRun = 4;

	/// <summary>Readable runs of a binary Office file, stored as UTF-16 or as 8-bit text.</summary>
	public static string FromBinaryOffice(byte[] data)
	{
		var text = new StringBuilder();
		AppendRuns(text, data, 2, (d, i) => (char)(d[i] | (d[i + 1] << 8)));
		AppendRuns(text, data, 1, (d, i) => (char)d[i]);
		return text.ToString();
	}

	private static void AppendRuns(StringBuilder text, byte[] data, int width, Func<byte[], int, char> read)
	{
		for (var offset = 0; offset < width; offset++)
		{
			var run = new StringBuilder();
			for (var i = offset; i + width <= data.Length; i += width)
			{
				var c = read(data, i);
				if (IsReadable(c))
				{
					run.Append(c);
					continue;
				}

				Flush(text, run);
			}

			Flush(text, run);
		}
	}

	private static bool IsReadable(char c)
		=> c is >= ' ' and < (char)0x7F || c is '\t' or '\r' or '\n' || (c >= 0xC0 && c <= 0x24F) || c is (char)0x2019 or (char)0x20AC;

	private static void Flush(StringBuilder text, StringBuilder run)
	{
		if (run.Length >= MinRun && run.ToString().Any(char.IsLetter))
			text.Append(run).Append('\n');
		run.Clear();
	}

	/// <summary>Text of an RTF document: groups and control words removed, accents decoded.</summary>
	public static string FromRtf(string rtf)
	{
		var text = new StringBuilder(rtf.Length / 2);
		var skipDepth = int.MaxValue;
		var depth = 0;
		for (var i = 0; i < rtf.Length; i++)
		{
			var c = rtf[i];
			switch (c)
			{
				case '{':
					depth++;
					// Font tables, styles, pictures: not text.
					if (i + 2 < rtf.Length && rtf[i + 1] == '\\' && (rtf[i + 2] == '*' || IsDestination(rtf, i + 2)))
						skipDepth = Math.Min(skipDepth, depth);
					break;
				case '}':
					if (depth == skipDepth)
						skipDepth = int.MaxValue;
					depth--;
					break;
				case '\\':
					i = ReadControl(rtf, i, depth < skipDepth ? text : null);
					break;
				case '\r' or '\n':
					break;
				default:
					if (depth < skipDepth)
						text.Append(c);
					break;
			}
		}

		return text.ToString();
	}

	private static bool IsDestination(string rtf, int start)
	{
		foreach (var word in new[] { "fonttbl", "colortbl", "stylesheet", "info", "pict", "header", "footer", "listtable", "listoverridetable", "rsidtbl", "generator", "xmlnstbl", "themedata", "datastore", "latentstyles" })
		{
			if (string.CompareOrdinal(rtf, start, word, 0, word.Length) == 0)
				return true;
		}

		return false;
	}

	/// <summary>Reads one control word or symbol starting at the backslash; returns the index of its last character.</summary>
	private static int ReadControl(string rtf, int i, StringBuilder? text)
	{
		if (i + 1 >= rtf.Length)
			return i;

		var next = rtf[i + 1];
		if (next == '\'' && i + 3 < rtf.Length)
		{
			if (int.TryParse(rtf.AsSpan(i + 2, 2), System.Globalization.NumberStyles.HexNumber, null, out var code))
				text?.Append((char)code);
			return i + 3;
		}

		if (!char.IsLetter(next))
		{
			if (next is '\\' or '{' or '}')
				text?.Append(next);
			return i + 1;
		}

		var start = i + 1;
		var end = start;
		while (end < rtf.Length && char.IsLetter(rtf[end]))
			end++;
		var word = rtf[start..end];
		var numberStart = end;
		if (end < rtf.Length && rtf[end] == '-')
			end++;
		while (end < rtf.Length && char.IsDigit(rtf[end]))
			end++;

		if (word == "u" && int.TryParse(rtf.AsSpan(numberStart, end - numberStart), out var unicode))
		{
			text?.Append((char)(unicode < 0 ? unicode + 65536 : unicode));

			// After the delimiter comes one fallback character for old readers.
			if (end < rtf.Length && rtf[end] == ' ')
				end++;
			if (end + 3 < rtf.Length && rtf[end] == '\\' && rtf[end + 1] == '\'')
				end += 4;
			else if (end < rtf.Length && rtf[end] is not ('\\' or '{' or '}'))
				end++;

			return end - 1;
		}
		else if (word is "par" or "line" or "row" or "cell" or "tab")
		{
			text?.Append(word == "tab" ? '\t' : '\n');
		}

		// A space after a control word belongs to it.
		if (end < rtf.Length && rtf[end] == ' ')
			end++;

		return end - 1;
	}
}
