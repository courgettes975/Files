// Copyright (c) NEXUS
// Licensed under the MIT License.

using Windows.Foundation;
using Windows.Graphics.Imaging;

namespace Nexus.Operations.Images;

public enum ImageFormat
{
	/// <summary>Same format as the source when it can be written, else JPEG.</summary>
	Keep,
	Jpeg,
	Png,
	Bmp,
	Tiff,
	Gif,
}

public sealed record ImageBatchOptions
{
	/// <summary>Largest side in pixels; 0 keeps the size. Images are never enlarged.</summary>
	public int MaxSide { get; init; }

	public ImageFormat Format { get; init; } = ImageFormat.Keep;

	/// <summary>JPEG quality, 1 to 100.</summary>
	public int Quality { get; init; } = 85;

	/// <summary>Folder of the new images; the originals are never changed.</summary>
	public string OutputFolder { get; init; } = string.Empty;
}

public sealed record ImageBatchProgress(int Done, int Total, string Path);

public sealed record ImageBatchResult(IReadOnlyList<string> Written, IReadOnlyList<(string Path, string Error)> Failures, long BytesBefore, long BytesAfter);

/// <summary>
/// Resizes, converts and compresses images in batch with the Windows imaging codecs.
/// The originals are never changed; metadata (location, camera) is not copied.
/// </summary>
public static class ImageBatch
{
	public static readonly IReadOnlySet<string> SupportedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".heic", ".webp", ".jxr", ".ico",
	};

	/// <summary>Size after resizing so that the largest side is at most <paramref name="maxSide"/>, never enlarged.</summary>
	public static (uint Width, uint Height) ComputeSize(uint width, uint height, int maxSide)
	{
		var largest = Math.Max(width, height);
		if (maxSide <= 0 || largest <= maxSide)
			return (width, height);

		var scale = (double)maxSide / largest;
		return (Math.Max(1, (uint)Math.Round(width * scale)), Math.Max(1, (uint)Math.Round(height * scale)));
	}

	/// <summary>Extension written for a source extension and the chosen format.</summary>
	public static string GetExtension(string sourceExtension, ImageFormat format)
		=> format switch
		{
			ImageFormat.Jpeg => ".jpg",
			ImageFormat.Png => ".png",
			ImageFormat.Bmp => ".bmp",
			ImageFormat.Tiff => ".tif",
			ImageFormat.Gif => ".gif",
			_ => sourceExtension.ToLowerInvariant() switch
			{
				".jpeg" or ".jpg" or ".png" or ".bmp" or ".gif" or ".tif" or ".tiff" => sourceExtension.ToLowerInvariant(),
				_ => ".jpg",
			},
		};

	/// <summary>Free path in <paramref name="folder"/>: "name.ext", then "name (2).ext"...</summary>
	public static string GetFreePath(string folder, string name, string extension, Func<string, bool> exists)
	{
		var path = Path.Combine(folder, name + extension);
		for (var i = 2; exists(path); i++)
			path = Path.Combine(folder, $"{name} ({i}){extension}");

		return path;
	}

	public static async Task<ImageBatchResult> RunAsync(IReadOnlyList<string> files, ImageBatchOptions options, IProgress<ImageBatchProgress>? progress = null, CancellationToken cancellationToken = default)
	{
		Directory.CreateDirectory(options.OutputFolder);
		var written = new List<string>();
		var failures = new List<(string, string)>();
		long before = 0, after = 0;

		for (var i = 0; i < files.Count; i++)
		{
			cancellationToken.ThrowIfCancellationRequested();
			var file = files[i];
			progress?.Report(new(i, files.Count, file));
			var extension = GetExtension(Path.GetExtension(file), options.Format);
			var output = GetFreePath(options.OutputFolder, Path.GetFileNameWithoutExtension(file), extension, File.Exists);
			try
			{
				await ConvertAsync(file, output, extension, options, cancellationToken);
				before += new FileInfo(file).Length;
				after += new FileInfo(output).Length;
				written.Add(output);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Runtime.InteropServices.COMException)
			{
				failures.Add((file, ex.Message));
				if (File.Exists(output))
					File.Delete(output);
			}
		}

		progress?.Report(new(files.Count, files.Count, string.Empty));
		return new(written, failures, before, after);
	}

	private static async Task ConvertAsync(string source, string output, string extension, ImageBatchOptions options, CancellationToken cancellationToken)
	{
		using var input = File.OpenRead(source).AsRandomAccessStream();
		var decoder = await BitmapDecoder.CreateAsync(input).AsTask(cancellationToken);

		// Photos turned by their EXIF orientation are written upright.
		var (width, height) = ComputeSize(decoder.OrientedPixelWidth, decoder.OrientedPixelHeight, options.MaxSide);
		var transform = new BitmapTransform { InterpolationMode = BitmapInterpolationMode.Fant };
		var turned = decoder.OrientedPixelWidth != decoder.PixelWidth;
		transform.ScaledWidth = turned ? height : width;
		transform.ScaledHeight = turned ? width : height;

		// JPEG and BMP have no transparency.
		var alpha = extension is ".png" or ".gif" or ".tif" or ".tiff" ? BitmapAlphaMode.Premultiplied : BitmapAlphaMode.Ignore;
		var pixels = await decoder.GetPixelDataAsync(
			BitmapPixelFormat.Bgra8,
			alpha,
			transform,
			ExifOrientationMode.RespectExifOrientation,
			ColorManagementMode.ColorManageToSRgb).AsTask(cancellationToken);

		await using var stream = new FileStream(output, FileMode.CreateNew, FileAccess.ReadWrite);
		using var outputStream = stream.AsRandomAccessStream();
		var encoderId = extension switch
		{
			".png" => BitmapEncoder.PngEncoderId,
			".bmp" => BitmapEncoder.BmpEncoderId,
			".gif" => BitmapEncoder.GifEncoderId,
			".tif" or ".tiff" => BitmapEncoder.TiffEncoderId,
			_ => BitmapEncoder.JpegEncoderId,
		};

		var properties = new BitmapPropertySet();
		if (encoderId == BitmapEncoder.JpegEncoderId)
			properties.Add("ImageQuality", new BitmapTypedValue(Math.Clamp(options.Quality, 1, 100) / 100f, PropertyType.Single));

		var encoder = await BitmapEncoder.CreateAsync(encoderId, outputStream, properties).AsTask(cancellationToken);
		encoder.SetPixelData(BitmapPixelFormat.Bgra8, alpha, width, height, decoder.DpiX, decoder.DpiY, pixels.DetachPixelData());
		await encoder.FlushAsync().AsTask(cancellationToken);
	}
}
