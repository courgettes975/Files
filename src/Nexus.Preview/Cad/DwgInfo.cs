// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace Nexus.Preview.Cad;

/// <summary>Version of an AutoCAD DWG file and the thumbnail it embeds.</summary>
public sealed record DwgInfo(string VersionCode, string Release, byte[]? Thumbnail)
{
	private static readonly byte[] PreviewSentinel = [0x1F, 0x25, 0x6D, 0x07, 0xD4, 0x36, 0x28, 0x28, 0x9D, 0x57, 0xCA, 0x3F, 0x9D, 0x44, 0x10, 0x2B];

	private static readonly Dictionary<string, string> Releases = new(StringComparer.Ordinal)
	{
		["MC0.0"] = "1.1",
		["AC1.2"] = "1.2",
		["AC1001"] = "2.2",
		["AC1002"] = "2.5",
		["AC1003"] = "2.6",
		["AC1004"] = "R9",
		["AC1006"] = "R10",
		["AC1009"] = "R11/R12",
		["AC1012"] = "R13",
		["AC1014"] = "R14",
		["AC1015"] = "2000-2002",
		["AC1018"] = "2004-2006",
		["AC1021"] = "2007-2009",
		["AC1024"] = "2010-2012",
		["AC1027"] = "2013-2017",
		["AC1032"] = "2018-2026",
	};

	public static DwgInfo? Read(string path)
	{
		using var stream = File.OpenRead(path);
		return Read(stream);
	}

	/// <summary>Returns null when the data does not start like a DWG file.</summary>
	public static DwgInfo? Read(Stream stream)
	{
		Span<byte> header = stackalloc byte[0x11];
		if (stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < header.Length)
			return null;

		var code = Encoding.ASCII.GetString(header[..6]).TrimEnd('\0');
		if (!code.StartsWith("AC", StringComparison.Ordinal) && !code.StartsWith("MC", StringComparison.Ordinal))
			return null;

		var release = Releases.GetValueOrDefault(code, code);

		// R13 and later: the address of the preview section is at 0x0D.
		byte[]? thumbnail = null;
		if (string.CompareOrdinal(code, "AC1012") >= 0 && code.Length == 6)
		{
			var address = BinaryPrimitives.ReadInt32LittleEndian(header[0x0D..]);
			thumbnail = ReadThumbnail(stream, address);
		}

		return new(code, release, thumbnail);
	}

	/// <summary>PNG data, or a BMP file built from the stored device independent bitmap.</summary>
	private static byte[]? ReadThumbnail(Stream stream, long address)
	{
		if (address <= 0 || address + 21 > stream.Length)
			return null;

		var head = new byte[16 + 4 + 1];
		stream.Position = address;
		if (stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) < head.Length || !head.AsSpan(0, 16).SequenceEqual(PreviewSentinel))
			return null;

		int count = head[20];
		var entries = new byte[count * 9];
		if (stream.ReadAtLeast(entries, entries.Length, throwOnEndOfStream: false) < entries.Length)
			return null;

		byte[]? bitmap = null;
		for (var i = 0; i < count; i++)
		{
			var kind = entries[i * 9];
			var start = BinaryPrimitives.ReadInt32LittleEndian(entries.AsSpan(i * 9 + 1));
			var size = BinaryPrimitives.ReadInt32LittleEndian(entries.AsSpan(i * 9 + 5));
			if (size <= 0 || size > 16 * 1024 * 1024 || start <= 0 || start + (long)size > stream.Length)
				continue;

			var data = new byte[size];
			stream.Position = start;
			if (stream.ReadAtLeast(data, size, throwOnEndOfStream: false) < size)
				continue;

			// 6 = PNG (2013 and later), 2 = BMP without its file header.
			if (kind == 6)
				return data;
			if (kind == 2)
				bitmap = ToBmpFile(data);
		}

		return bitmap;
	}

	internal static byte[]? ToBmpFile(byte[] dib)
	{
		if (dib.Length < 40)
			return null;

		var infoSize = BinaryPrimitives.ReadInt32LittleEndian(dib);
		var bitCount = BinaryPrimitives.ReadUInt16LittleEndian(dib.AsSpan(14));
		var colorsUsed = BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(32));
		var paletteColors = colorsUsed > 0 ? colorsUsed : bitCount <= 8 ? 1 << bitCount : 0;

		// Computed in 64 bits: hostile header values must not wrap around
		var offset = 14L + infoSize + paletteColors * 4L;
		if (infoSize < 40 || paletteColors < 0 || offset > 14 + dib.Length)
			return null;

		var file = new byte[14 + dib.Length];
		file[0] = (byte)'B';
		file[1] = (byte)'M';
		BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2), file.Length);
		BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(10), (int)offset);
		dib.CopyTo(file, 14);
		return file;
	}
}
