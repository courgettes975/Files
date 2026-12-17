// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Nexus.Operations.Rename;

/// <summary>
/// Reads the date a photo was taken (EXIF DateTimeOriginal) from a JPEG file.
/// </summary>
public static class ExifDate
{
	private const ushort TagDateTimeOriginal = 0x9003;
	private const ushort TagDateTime = 0x0132;
	private const ushort TagExifPointer = 0x8769;

	/// <returns>The date, or null when the file has none or is not a JPEG.</returns>
	public static DateTime? Read(string path)
	{
		var extension = Path.GetExtension(path);
		if (!extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
			return null;

		try
		{
			using var stream = File.OpenRead(path);
			return ReadJpeg(stream);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or EndOfStreamException or ArgumentException)
		{
			return null;
		}
	}

	public static DateTime? ReadJpeg(Stream stream)
	{
		using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);
		if (ReadUInt16BigEndian(reader) != 0xFFD8)
			return null;

		while (stream.Position < stream.Length)
		{
			if (reader.ReadByte() != 0xFF)
				return null;

			var marker = reader.ReadByte();
			if (marker is 0xD9 or 0xDA)
				return null;

			var length = ReadUInt16BigEndian(reader);
			if (length < 2)
				return null;

			var segment = reader.ReadBytes(length - 2);
			if (marker == 0xE1 && segment.Length > 14 && segment.AsSpan(0, 6).SequenceEqual("Exif\0\0"u8))
				return ReadTiff(segment.AsSpan(6));
		}

		return null;
	}

	private static DateTime? ReadTiff(ReadOnlySpan<byte> tiff)
	{
		var littleEndian = tiff[0] == 'I';
		ushort U16(ReadOnlySpan<byte> data, int offset) => littleEndian ? BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]) : BinaryPrimitives.ReadUInt16BigEndian(data[offset..]);
		uint U32(ReadOnlySpan<byte> data, int offset) => littleEndian ? BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]) : BinaryPrimitives.ReadUInt32BigEndian(data[offset..]);

		string? FindString(ReadOnlySpan<byte> data, int ifd, ushort tag, out uint pointer)
		{
			pointer = 0;
			if (ifd <= 0 || ifd + 2 > data.Length)
				return null;

			string? found = null;
			var count = U16(data, ifd);
			for (var i = 0; i < count; i++)
			{
				var entry = ifd + 2 + i * 12;
				if (entry + 12 > data.Length)
					break;

				var entryTag = U16(data, entry);
				if (entryTag == TagExifPointer)
					pointer = U32(data, entry + 8);

				if (entryTag == tag && found is null)
				{
					var length = (int)U32(data, entry + 4);
					var offset = length <= 4 ? entry + 8 : (int)U32(data, entry + 8);
					if (offset >= 0 && length >= 0 && offset + length <= data.Length)
						found = Encoding.ASCII.GetString(data.Slice(offset, length)).TrimEnd('\0', ' ');
				}
			}

			return found;
		}

		var first = (int)U32(tiff, 4);
		var modified = FindString(tiff, first, TagDateTime, out var exifIfd);
		var original = exifIfd > 0 ? FindString(tiff, (int)exifIfd, TagDateTimeOriginal, out _) : null;
		return Parse(original) ?? Parse(modified);
	}

	private static ushort ReadUInt16BigEndian(BinaryReader reader)
		=> BinaryPrimitives.ReadUInt16BigEndian(reader.ReadBytes(2));

	private static DateTime? Parse(string? value)
		=> value is not null && DateTime.TryParseExact(value, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
			? date
			: null;
}
