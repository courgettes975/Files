// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Security.Cryptography;

namespace Nexus.Operations.Space
{
	/// <summary>Files with the same content.</summary>
	public sealed record DuplicateGroup(long Size, string Hash, IReadOnlyList<DuplicateFile> Files)
	{
		/// <summary>Space freed by keeping only one copy.</summary>
		public long Wasted
			=> Size * (Files.Count - 1);
	}

	public sealed record DuplicateFile(string Path, DateTime LastWriteUtc);

	/// <summary>Progress of a duplicate search.</summary>
	public readonly record struct DuplicateProgress(string Step, long Done, long Total);

	/// <summary>
	/// Finds files with the same content: same size, then same start and end, then same SHA-256.
	/// </summary>
	public static class DuplicateFinder
	{
		private const int SampleSize = 64 * 1024;

		private static readonly EnumerationOptions Options = new()
		{
			IgnoreInaccessible = true,
			AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
			RecurseSubdirectories = true,
		};

		/// <param name="minSize">Smaller files are ignored.</param>
		public static Task<IReadOnlyList<DuplicateGroup>> FindAsync(IEnumerable<string> roots, long minSize = 1, IProgress<DuplicateProgress>? progress = null, CancellationToken cancellationToken = default)
			=> Task.Run(() => Find(roots, minSize, progress, cancellationToken), cancellationToken);

		public static IReadOnlyList<DuplicateGroup> Find(IEnumerable<string> roots, long minSize = 1, IProgress<DuplicateProgress>? progress = null, CancellationToken cancellationToken = default)
		{
			// 1. Group by size.
			var bySize = new Dictionary<long, List<FileInfo>>();
			var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			long listed = 0;
			foreach (var root in roots.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase))
			{
				if (!Directory.Exists(root))
					continue;

				foreach (var file in new DirectoryInfo(root).EnumerateFiles("*", Options))
				{
					cancellationToken.ThrowIfCancellationRequested();
					long length;
					try
					{
						length = file.Length;
					}
					catch (IOException)
					{
						continue;
					}

					if (length < Math.Max(1, minSize) || !seen.Add(file.FullName))
						continue;

					if (!bySize.TryGetValue(length, out var list))
						bySize[length] = list = [];

					list.Add(file);
					if (++listed % 2000 == 0)
						progress?.Report(new DuplicateProgress("list", listed, 0));
				}
			}

			var candidates = bySize.Values.Where(list => list.Count > 1).ToList();
			var total = candidates.Sum(list => (long)list.Count);
			long done = 0;
			var groups = new List<DuplicateGroup>();

			foreach (var sameSize in candidates)
			{
				cancellationToken.ThrowIfCancellationRequested();
				var size = sameSize[0].Length;

				// 2. Same start and end, then 3. same full content. Small files are hashed whole right away.
				List<List<FileInfo>> sameStart = size <= SampleSize * 2
					? [sameSize]
					: GroupByKey(sameSize, file => Sample(file.FullName, size)).Values.Where(list => list.Count > 1).ToList();

				foreach (var files in sameStart)
				{
					foreach (var (hash, same) in GroupByKey(files, file => Hash(file.FullName, cancellationToken)))
					{
						if (same.Count < 2)
							continue;

						groups.Add(new DuplicateGroup(size, hash, same
							.Select(file => new DuplicateFile(file.FullName, file.LastWriteTimeUtc))
							.OrderBy(file => file.Path, StringComparer.OrdinalIgnoreCase)
							.ToList()));
					}
				}

				done += sameSize.Count;
				progress?.Report(new DuplicateProgress("compare", done, total));
			}

			return groups.OrderByDescending(group => group.Wasted).ToList();
		}

		/// <summary>Picks the files to remove so that one copy of each group is kept.</summary>
		/// <param name="keepNewest">Keep the most recently changed copy, otherwise the oldest.</param>
		public static IReadOnlyList<string> SelectExtraCopies(IEnumerable<DuplicateGroup> groups, bool keepNewest)
			=> groups.SelectMany(group =>
				{
					var ordered = keepNewest
						? group.Files.OrderByDescending(file => file.LastWriteUtc)
						: group.Files.OrderBy(file => file.LastWriteUtc);
					return ordered.ThenBy(file => file.Path.Length).Skip(1).Select(file => file.Path);
				})
				.ToList();

		private static Dictionary<string, List<FileInfo>> GroupByKey(List<FileInfo> files, Func<FileInfo, string?> key)
		{
			var result = new Dictionary<string, List<FileInfo>>(StringComparer.Ordinal);
			foreach (var file in files)
			{
				if (key(file) is not { } value)
					continue;

				if (!result.TryGetValue(value, out var list))
					result[value] = list = [];

				list.Add(file);
			}

			return result;
		}

		private static string? Sample(string path, long size)
		{
			try
			{
				using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.None);
				var buffer = new byte[SampleSize * 2];
				stream.ReadExactly(buffer, 0, SampleSize);
				stream.Seek(size - SampleSize, SeekOrigin.Begin);
				stream.ReadExactly(buffer, SampleSize, SampleSize);
				return Convert.ToHexString(SHA256.HashData(buffer));
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				return null;
			}
		}

		private static string? Hash(string path, CancellationToken cancellationToken)
		{
			try
			{
				cancellationToken.ThrowIfCancellationRequested();
				using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
				return Convert.ToHexString(SHA256.HashData(stream));
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				return null;
			}
		}
	}
}
