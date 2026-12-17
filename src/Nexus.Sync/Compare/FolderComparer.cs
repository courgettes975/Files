// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Security.Cryptography;

namespace Nexus.Sync.Compare;

/// <summary>Result of comparing one path present on either side.</summary>
public enum CompareStatus
{
	Same,
	LeftOnly,
	RightOnly,
	/// <summary>Same size and date, different content (only found when content is compared).</summary>
	Different,
	LeftNewer,
	RightNewer,
	/// <summary>A file on one side and a folder on the other.</summary>
	TypeMismatch,
}

/// <summary>Side information: null when the path does not exist on that side.</summary>
public sealed record CompareSide(bool IsFolder, long Size, DateTime LastWriteUtc);

/// <summary>One relative path of the comparison.</summary>
public sealed record CompareEntry(string RelativePath, CompareStatus Status, CompareSide? Left, CompareSide? Right)
{
	public bool IsFolder
		=> (Left ?? Right)!.IsFolder;
}

public sealed record CompareOptions
{
	/// <summary>Compares file contents (SHA-256) when sizes match, instead of trusting the dates.</summary>
	public bool CompareContent { get; init; }

	/// <summary>Dates closer than this are equal (FAT and network drives round them).</summary>
	public TimeSpan DateTolerance { get; init; } = TimeSpan.FromSeconds(2);

	/// <summary>Also lists identical entries.</summary>
	public bool IncludeSame { get; init; } = true;

	/// <summary>Files and folders with these names are skipped, with all their contents.</summary>
	public IReadOnlyCollection<string> ExcludedNames { get; init; } = [];
}

/// <summary>Compares two folder trees by relative path.</summary>
public static class FolderComparer
{
	public static Task<IReadOnlyList<CompareEntry>> CompareAsync(string left, string right, CompareOptions? options = null, CancellationToken cancellationToken = default)
		=> Task.Run(() => Compare(left, right, options ?? new(), cancellationToken), cancellationToken);

	public static IReadOnlyList<CompareEntry> Compare(string left, string right, CompareOptions options, CancellationToken cancellationToken = default)
	{
		var leftItems = Scan(left, options.ExcludedNames, cancellationToken);
		var rightItems = Scan(right, options.ExcludedNames, cancellationToken);
		var result = new List<CompareEntry>();

		foreach (var path in leftItems.Keys.Union(rightItems.Keys, StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
		{
			cancellationToken.ThrowIfCancellationRequested();
			leftItems.TryGetValue(path, out var l);
			rightItems.TryGetValue(path, out var r);
			var status = GetStatus(path, l, r, left, right, options);
			if (status != CompareStatus.Same || options.IncludeSame)
				result.Add(new(path, status, l, r));
		}

		return result;
	}

	/// <summary>Compares two files: same size and same SHA-256.</summary>
	public static bool HaveSameContent(string left, string right)
	{
		if (new FileInfo(left).Length != new FileInfo(right).Length)
			return false;

		return Hash(left).AsSpan().SequenceEqual(Hash(right));
	}

	private static CompareStatus GetStatus(string path, CompareSide? l, CompareSide? r, string leftRoot, string rightRoot, CompareOptions options)
	{
		if (l is null)
			return CompareStatus.RightOnly;
		if (r is null)
			return CompareStatus.LeftOnly;
		if (l.IsFolder != r.IsFolder)
			return CompareStatus.TypeMismatch;
		if (l.IsFolder)
			return CompareStatus.Same;

		var sameDate = (l.LastWriteUtc - r.LastWriteUtc).Duration() <= options.DateTolerance;
		if (l.Size == r.Size && (sameDate || options.CompareContent))
		{
			if (!options.CompareContent || HaveSameContent(Path.Combine(leftRoot, path), Path.Combine(rightRoot, path)))
				return CompareStatus.Same;
			if (sameDate)
				return CompareStatus.Different;
		}

		if (sameDate)
			return CompareStatus.Different;

		return l.LastWriteUtc > r.LastWriteUtc ? CompareStatus.LeftNewer : CompareStatus.RightNewer;
	}

	private static Dictionary<string, CompareSide> Scan(string root, IReadOnlyCollection<string> excluded, CancellationToken cancellationToken)
	{
		var items = new Dictionary<string, CompareSide>(StringComparer.OrdinalIgnoreCase);
		var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
		foreach (var info in new DirectoryInfo(root).EnumerateFileSystemInfos("*", options))
		{
			cancellationToken.ThrowIfCancellationRequested();
			var relative = Path.GetRelativePath(root, info.FullName);
			if (excluded.Count > 0 && relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => excluded.Contains(part, StringComparer.OrdinalIgnoreCase)))
				continue;

			items[relative] = info is FileInfo file
				? new(false, file.Length, file.LastWriteTimeUtc)
				: new(true, 0, info.LastWriteTimeUtc);
		}

		return items;
	}

	private static byte[] Hash(string path)
	{
		using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1024 * 1024, FileOptions.SequentialScan);
		return SHA256.HashData(stream);
	}
}
