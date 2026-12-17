// Copyright (c) NEXUS
// Licensed under the MIT License.

using Nexus.Operations.Images;
using Windows.Graphics.Imaging;

namespace Nexus.Operations.Tests;

[TestClass]
public sealed class ImageBatchTests
{
	[TestMethod]
	public void ComputesSizeWithoutEnlarging()
	{
		Assert.AreEqual((1920u, 1080u), ImageBatch.ComputeSize(3840, 2160, 1920));
		Assert.AreEqual((1080u, 1920u), ImageBatch.ComputeSize(2160, 3840, 1920));
		Assert.AreEqual((800u, 600u), ImageBatch.ComputeSize(800, 600, 1920));
		Assert.AreEqual((800u, 600u), ImageBatch.ComputeSize(800, 600, 0));
	}

	[TestMethod]
	public void ChoosesExtensionAndFreePath()
	{
		Assert.AreEqual(".png", ImageBatch.GetExtension(".PNG", ImageFormat.Keep));
		Assert.AreEqual(".jpg", ImageBatch.GetExtension(".heic", ImageFormat.Keep));
		Assert.AreEqual(".tif", ImageBatch.GetExtension(".jpg", ImageFormat.Tiff));

		var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.Combine("out", "a.jpg"), Path.Combine("out", "a (2).jpg") };
		Assert.AreEqual(Path.Combine("out", "a (3).jpg"), ImageBatch.GetFreePath("out", "a", ".jpg", taken.Contains));
	}

	[TestMethod]
	public async Task ResizesAndConvertsWithoutTouchingTheOriginal()
	{
		using var folder = new TempFolder();
		var source = Path.Combine(folder.Path, "photo.png");
		await WritePngAsync(source, 400, 200);
		var original = await File.ReadAllBytesAsync(source);

		var output = Path.Combine(folder.Path, "out");
		var result = await ImageBatch.RunAsync([source, Path.Combine(folder.Path, "missing.png")], new() { MaxSide = 100, Format = ImageFormat.Jpeg, OutputFolder = output });

		Assert.AreEqual(1, result.Written.Count);
		Assert.AreEqual(1, result.Failures.Count);
		CollectionAssert.AreEqual(original, await File.ReadAllBytesAsync(source));

		using var stream = File.OpenRead(result.Written[0]).AsRandomAccessStream();
		var decoder = await BitmapDecoder.CreateAsync(stream);
		Assert.AreEqual(BitmapDecoder.JpegDecoderId, decoder.DecoderInformation.CodecId);
		Assert.AreEqual(100u, decoder.PixelWidth);
		Assert.AreEqual(50u, decoder.PixelHeight);
	}

	private static async Task WritePngAsync(string path, uint width, uint height)
	{
		var pixels = new byte[width * height * 4];
		for (var i = 0; i < pixels.Length; i += 4)
		{
			pixels[i] = (byte)(i % 255);
			pixels[i + 3] = 255;
		}

		await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite);
		using var stream = file.AsRandomAccessStream();
		var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
		encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, width, height, 96, 96, pixels);
		await encoder.FlushAsync();
	}
}
