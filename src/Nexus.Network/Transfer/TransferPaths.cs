// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Network.Transfer;

/// <summary>
/// Builds the relative paths sent to a peer and checks those received from one.
/// </summary>
public static class TransferPaths
{
	private static readonly char[] InvalidNameChars = ['<', '>', ':', '"', '|', '?', '*', '\\', '/'];

	/// <summary>
	/// Lists the files to send. A folder is sent with its content, under its own name.
	/// </summary>
	public static List<(string FullPath, string RelativePath)> Expand(IEnumerable<string> paths)
	{
		var result = new List<(string, string)>();
		foreach (var path in paths)
		{
			var fullPath = Path.GetFullPath(path);
			if (File.Exists(fullPath))
			{
				result.Add((fullPath, Path.GetFileName(fullPath)));
			}
			else if (Directory.Exists(fullPath))
			{
				var root = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(fullPath)) ?? fullPath;
				foreach (var file in Directory.EnumerateFiles(fullPath, "*", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
					result.Add((file, Path.GetRelativePath(root, file).Replace('\\', '/')));
			}
			else
			{
				throw new FileNotFoundException("File or folder not found.", fullPath);
			}
		}

		return result;
	}

	/// <summary>
	/// Returns true if a received relative path is safe: relative, without "..", empty or invalid segments.
	/// </summary>
	public static bool IsSafeRelativePath(string? relativePath)
	{
		if (string.IsNullOrWhiteSpace(relativePath) || relativePath.Length > 1024)
			return false;

		var segments = relativePath.Split('/');
		foreach (var segment in segments)
		{
			if (segment.Length == 0 ||
				segment is "." or ".." ||
				segment.EndsWith(' ') ||
				segment.EndsWith('.') ||
				segment.IndexOfAny(InvalidNameChars) >= 0 ||
				segment.Any(char.IsControl))
			{
				return false;
			}
		}

		return true;
	}

	/// <summary>
	/// Resolves a received relative path under <paramref name="destinationFolder"/>.
	/// Throws if the path is unsafe or would leave the destination folder.
	/// </summary>
	public static string Resolve(string destinationFolder, string relativePath)
	{
		if (!IsSafeRelativePath(relativePath))
			throw new InvalidDataException($"Unsafe path received: {relativePath}");

		var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destinationFolder)) + Path.DirectorySeparatorChar;
		var fullPath = Path.GetFullPath(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
		if (!fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
			throw new InvalidDataException($"Unsafe path received: {relativePath}");

		return fullPath;
	}

	/// <summary>
	/// Returns <paramref name="path"/>, or "name (2).ext", "name (3).ext"... if it already exists.
	/// </summary>
	public static string GetAvailablePath(string path)
	{
		if (!File.Exists(path) && !Directory.Exists(path))
			return path;

		var folder = Path.GetDirectoryName(path) ?? string.Empty;
		var name = Path.GetFileNameWithoutExtension(path);
		var extension = Path.GetExtension(path);
		for (var i = 2; ; i++)
		{
			var candidate = Path.Combine(folder, $"{name} ({i}){extension}");
			if (!File.Exists(candidate) && !Directory.Exists(candidate))
				return candidate;
		}
	}
}
