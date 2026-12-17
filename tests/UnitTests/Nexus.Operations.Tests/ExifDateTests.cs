// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Text;

namespace Nexus.Operations.Tests;

[TestClass]
public sealed class ExifDateTests
{
	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	public void ReadsDateTakenFromJpeg(bool littleEndian)
	{
		using var stream = new MemoryStream(BuildJpeg(littleEndian, "2026:07:14 18:30:05", "2026:08:01 09:00:00"));
		Assert.AreEqual(new DateTime(2026, 7, 14, 18, 30, 5), ExifDate.ReadJpeg(stream));
	}

	[TestMethod]
	public void FallsBackToDateTime()
	{
		using var stream = new MemoryStream(BuildJpeg(true, null, "2026:08:01 09:00:00"));
		Assert.AreEqual(new DateTime(2026, 8, 1, 9, 0, 0), ExifDate.ReadJpeg(stream));
	}

	[TestMethod]
	public void NoExif()
	{
		using var stream = new MemoryStream([0xFF, 0xD8, 0xFF, 0xD9]);
		Assert.IsNull(ExifDate.ReadJpeg(stream));
		using var notJpeg = new MemoryStream(Encoding.ASCII.GetBytes("hello world"));
		Assert.IsNull(ExifDate.ReadJpeg(notJpeg));
	}

	/// <summary>Builds a JPEG header with an EXIF block: IFD0 (DateTime, pointer to EXIF IFD), EXIF IFD (DateTimeOriginal).</summary>
	private static byte[] BuildJpeg(bool littleEndian, string? original, string modified)
	{
		var tiff = new List<byte>();
		void U16(int value) => tiff.AddRange(littleEndian ? [(byte)value, (byte)(value >> 8)] : [(byte)(value >> 8), (byte)value]);
		void U32(int value) => tiff.AddRange(littleEndian
			? [(byte)value, (byte)(value >> 8), (byte)(value >> 16), (byte)(value >> 24)]
			: [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value]);

		tiff.AddRange(littleEndian ? "II"u8.ToArray() : "MM"u8.ToArray());
		U16(42);
		U32(8);

		// IFD0 at 8: 2 entries, then next IFD offset.
		var ifd0Size = 2 + 2 * 12 + 4;
		var exifIfd = 8 + ifd0Size;
		var exifSize = 2 + 12 + 4;
		var dataStart = exifIfd + exifSize;
		U16(2);
		U16(0x0132); U16(2); U32(20); U32(dataStart);
		U16(0x8769); U16(4); U32(1); U32(exifIfd);
		U32(0);

		U16(original is null ? 0 : 1);
		if (original is not null)
		{
			U16(0x9003); U16(2); U32(20); U32(dataStart + 20);
		}
		else
		{
			tiff.AddRange(new byte[12]);
		}

		U32(0);
		tiff.AddRange(Encoding.ASCII.GetBytes(modified + "\0"));
		if (original is not null)
			tiff.AddRange(Encoding.ASCII.GetBytes(original + "\0"));

		var exif = "Exif\0\0"u8.ToArray().Concat(tiff).ToArray();
		var jpeg = new List<byte> { 0xFF, 0xD8, 0xFF, 0xE1, (byte)((exif.Length + 2) >> 8), (byte)(exif.Length + 2) };
		jpeg.AddRange(exif);
		jpeg.AddRange([0xFF, 0xD9]);
		return jpeg.ToArray();
	}
}
