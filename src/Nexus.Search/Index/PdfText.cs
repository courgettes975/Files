// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Nexus.Search.Index;

/// <summary>
/// Extracts the text of a PDF well enough to search it: text operators of the page streams,
/// decoded with the fonts' ToUnicode maps when there are some. Not a full PDF reader:
/// scanned pages (images) and encrypted files give no text.
/// </summary>
public static class PdfText
{
	private static readonly Encoding Latin1 = Encoding.Latin1;

	public static string Extract(string path, CancellationToken cancellationToken = default)
		=> Extract(File.ReadAllBytes(path), cancellationToken);

	public static string Extract(byte[] pdf, CancellationToken cancellationToken = default)
	{
		var streams = ReadStreams(pdf, cancellationToken);

		// One map for the whole file: fonts rarely disagree on a code, and it is enough for a search.
		var map = new Dictionary<int, string>();
		var twoByteCodes = false;
		foreach (var data in streams)
		{
			if (IndexOf(data, "begincmap"u8) >= 0)
				twoByteCodes |= ReadCMap(Latin1.GetString(data), map);
		}

		var text = new StringBuilder();
		foreach (var data in streams)
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (IndexOf(data, "begincmap"u8) < 0 && (IndexOf(data, "Tj"u8) >= 0 || IndexOf(data, "TJ"u8) >= 0))
				ReadContent(data, map, twoByteCodes, text);
		}

		return text.ToString();
	}

	/// <summary>Contents of the "stream ... endstream" blocks, inflated when they use FlateDecode only.</summary>
	private static List<byte[]> ReadStreams(byte[] pdf, CancellationToken cancellationToken)
	{
		var result = new List<byte[]>();
		var position = 0;
		while ((position = IndexOf(pdf, "stream"u8, position)) >= 0)
		{
			cancellationToken.ThrowIfCancellationRequested();

			// Skip "endstream".
			if (position >= 3 && pdf[position - 3] == 'e' && pdf[position - 2] == 'n' && pdf[position - 1] == 'd')
			{
				position += 6;
				continue;
			}

			var start = position + 6;
			if (start < pdf.Length && pdf[start] == '\r')
				start++;
			if (start < pdf.Length && pdf[start] == '\n')
				start++;

			var end = IndexOf(pdf, "endstream"u8, start);
			if (end < 0)
				break;

			// The dictionary before "stream" says how the data is encoded.
			var dictionaryStart = Math.Max(0, LastIndexOf(pdf, "obj"u8, position));
			var dictionary = Latin1.GetString(pdf, dictionaryStart, position - dictionaryStart);
			var data = pdf.AsSpan(start, end - start).ToArray();
			if (dictionary.Contains("/FlateDecode", StringComparison.Ordinal))
			{
				if (CountFilters(dictionary) == 1 && Inflate(data) is { } inflated)
					result.Add(inflated);
			}
			else if (!dictionary.Contains("/Filter", StringComparison.Ordinal))
			{
				result.Add(data);
			}

			position = end + 9;
		}

		return result;
	}

	private static int CountFilters(string dictionary)
		=> new[] { "/FlateDecode", "/LZWDecode", "/ASCII85Decode", "/ASCIIHexDecode", "/RunLengthDecode", "/DCTDecode", "/JPXDecode", "/CCITTFaxDecode", "/JBIG2Decode" }
			.Count(filter => dictionary.Contains(filter, StringComparison.Ordinal));

	private static byte[]? Inflate(byte[] data)
	{
		try
		{
			using var input = new MemoryStream(data);
			using var zlib = new ZLibStream(input, CompressionMode.Decompress);
			using var output = new MemoryStream();
			zlib.CopyTo(output);
			return output.ToArray();
		}
		catch (InvalidDataException)
		{
			// Some writers leave out the zlib header.
			try
			{
				using var input = new MemoryStream(data, 2, Math.Max(0, data.Length - 2));
				using var deflate = new DeflateStream(input, CompressionMode.Decompress);
				using var output = new MemoryStream();
				deflate.CopyTo(output);
				return output.ToArray();
			}
			catch (InvalidDataException)
			{
				return null;
			}
		}
	}

	/// <summary>Reads bfchar and bfrange entries; returns true when the codes take two bytes.</summary>
	private static bool ReadCMap(string cmap, Dictionary<int, string> map)
	{
		var twoBytes = false;
		foreach (var block in Blocks(cmap, "beginbfchar", "endbfchar"))
		{
			var hex = HexStrings(block);
			for (var i = 0; i + 1 < hex.Count; i += 2)
			{
				twoBytes |= hex[i].Length > 2;
				map[Convert.ToInt32(hex[i], 16)] = Utf16(hex[i + 1]);
			}
		}

		foreach (var block in Blocks(cmap, "beginbfrange", "endbfrange"))
		{
			foreach (var line in block.Split('\n'))
			{
				var hex = HexStrings(line);
				if (hex.Count < 3)
					continue;

				twoBytes |= hex[0].Length > 2;
				var low = Convert.ToInt32(hex[0], 16);
				var high = Math.Min(Convert.ToInt32(hex[1], 16), low + 0xFFFF);
				if (line.Contains('['))
				{
					// Explicit list of destinations.
					for (var code = low; code <= high && code - low + 2 < hex.Count; code++)
						map[code] = Utf16(hex[code - low + 2]);
				}
				else
				{
					var first = Utf16(hex[2]);
					if (first.Length == 0)
						continue;

					for (var code = low; code <= high; code++)
						map[code] = first[..^1] + (char)(first[^1] + code - low);
				}
			}
		}

		return twoBytes;
	}

	private static IEnumerable<string> Blocks(string text, string begin, string end)
	{
		var position = 0;
		while ((position = text.IndexOf(begin, position, StringComparison.Ordinal)) >= 0)
		{
			var stop = text.IndexOf(end, position, StringComparison.Ordinal);
			if (stop < 0)
				yield break;

			yield return text[(position + begin.Length)..stop];
			position = stop;
		}
	}

	private static List<string> HexStrings(string text)
	{
		var result = new List<string>();
		var position = 0;
		while ((position = text.IndexOf('<', position)) >= 0)
		{
			var end = text.IndexOf('>', position);
			if (end < 0)
				break;

			var hex = string.Concat(text[(position + 1)..end].Where(Uri.IsHexDigit));
			if (hex.Length > 0)
				result.Add(hex);
			position = end + 1;
		}

		return result;
	}

	private static string Utf16(string hex)
	{
		var builder = new StringBuilder();
		for (var i = 0; i + 4 <= hex.Length; i += 4)
			builder.Append((char)int.Parse(hex.AsSpan(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
		if (hex.Length is 2)
			builder.Append((char)Convert.ToInt32(hex, 16));
		return builder.ToString();
	}

	/// <summary>Reads the strings shown by Tj, TJ, ' and " and the line moves between them.</summary>
	private static void ReadContent(byte[] data, Dictionary<int, string> map, bool twoByteCodes, StringBuilder text)
	{
		var pending = new List<(byte[] Bytes, bool Hex)>();
		var i = 0;
		while (i < data.Length)
		{
			var c = data[i];
			if (c == '(')
			{
				pending.Add((ReadLiteral(data, ref i), false));
				continue;
			}

			if (c == '<' && i + 1 < data.Length && data[i + 1] == '<')
			{
				i += 2;
				continue;
			}

			if (c == '<')
			{
				pending.Add((ReadHex(data, ref i), true));
				continue;
			}

			if (c == '-' || (c >= '0' && c <= '9'))
			{
				// A large negative kerning inside TJ is a space between words.
				var start = i;
				while (i < data.Length && (data[i] == '-' || data[i] == '.' || (data[i] >= '0' && data[i] <= '9')))
					i++;
				if (pending.Count > 0 && double.TryParse(Encoding.ASCII.GetString(data, start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out var kern) && kern < -200)
					pending.Add(([(byte)' '], false));
				continue;
			}

			if (IsLetter(c) || c == '\'' || c == '"' || c == '*')
			{
				var start = i;
				while (i < data.Length && (IsLetter(data[i]) || data[i] == '*' || data[i] == '\'' || data[i] == '"'))
					i++;
				var op = Encoding.ASCII.GetString(data, start, i - start);
				switch (op)
				{
					case "Tj" or "TJ" or "'" or "\"":
						if (op is "'" or "\"")
							NewLine(text);
						foreach (var (bytes, hex) in pending)
							text.Append(bytes is [(byte)' '] && !hex ? " " : Decode(bytes, hex, map, twoByteCodes));
						break;
					case "Td" or "TD" or "T*" or "ET" or "Tm":
						NewLine(text);
						break;
				}

				pending.Clear();
				continue;
			}

			i++;
		}
	}

	private static void NewLine(StringBuilder text)
	{
		if (text.Length > 0 && text[^1] != '\n')
			text.Append('\n');
	}

	private static string Decode(byte[] bytes, bool hex, Dictionary<int, string> map, bool twoByteCodes)
	{
		if (map.Count == 0)
			return Latin1.GetString(bytes);

		var builder = new StringBuilder();
		if (twoByteCodes && (hex || bytes.Length % 2 == 0))
		{
			for (var i = 0; i + 1 < bytes.Length; i += 2)
			{
				var code = (bytes[i] << 8) | bytes[i + 1];
				builder.Append(map.TryGetValue(code, out var s) ? s : string.Empty);
			}
		}
		else
		{
			foreach (var b in bytes)
				builder.Append(map.TryGetValue(b, out var s) ? s : ((char)b).ToString());
		}

		return builder.ToString();
	}

	private static byte[] ReadLiteral(byte[] data, ref int i)
	{
		var result = new List<byte>();
		var depth = 0;
		i++;
		while (i < data.Length)
		{
			var c = data[i++];
			if (c == '\\' && i < data.Length)
			{
				var e = data[i++];
				switch (e)
				{
					case (byte)'n': result.Add((byte)'\n'); break;
					case (byte)'r': result.Add((byte)'\r'); break;
					case (byte)'t': result.Add((byte)'\t'); break;
					case (byte)'b' or (byte)'f': break;
					case (byte)'\r' or (byte)'\n': break;
					case >= (byte)'0' and <= (byte)'7':
						var value = e - '0';
						for (var k = 0; k < 2 && i < data.Length && data[i] >= '0' && data[i] <= '7'; k++)
							value = value * 8 + (data[i++] - '0');
						result.Add((byte)value);
						break;
					default: result.Add(e); break;
				}
			}
			else if (c == '(')
			{
				depth++;
				result.Add(c);
			}
			else if (c == ')')
			{
				if (depth-- == 0)
					break;
				result.Add(c);
			}
			else
			{
				result.Add(c);
			}
		}

		return [.. result];
	}

	private static byte[] ReadHex(byte[] data, ref int i)
	{
		var end = Array.IndexOf(data, (byte)'>', i);
		if (end < 0)
			end = data.Length;

		var hex = string.Concat(Latin1.GetString(data, i + 1, end - i - 1).Where(Uri.IsHexDigit));
		if (hex.Length % 2 == 1)
			hex += "0";
		i = end + 1;
		return Convert.FromHexString(hex);
	}

	private static bool IsLetter(byte c)
		=> (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');

	private static int IndexOf(byte[] data, ReadOnlySpan<byte> value, int start = 0)
	{
		if (start >= data.Length)
			return -1;

		var index = data.AsSpan(start).IndexOf(value);
		return index < 0 ? -1 : start + index;
	}

	private static int LastIndexOf(byte[] data, ReadOnlySpan<byte> value, int before)
		=> data.AsSpan(0, before).LastIndexOf(value);
}
