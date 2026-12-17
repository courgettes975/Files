// Copyright (c) NEXUS
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Nexus.Security.Shred;

/// <summary>Progress of a secure erase: files done out of the total, and the file being erased.</summary>
public readonly record struct ShredProgress(int FilesDone, int FilesTotal, string CurrentPath);

/// <summary>Outcome of a secure erase.</summary>
public sealed record ShredResult(int FilesErased, int FoldersRemoved, IReadOnlyList<(string Path, string Error)> Failures);

/// <summary>
/// Overwrites files before deleting them, so that their content cannot be recovered from the disk.
/// On SSDs and copy-on-write or cloud-synced folders the drive may keep old blocks: the erase is then best effort.
/// </summary>
public static class SecureEraser
{
	private const int BufferSize = 1024 * 1024;

	/// <summary>Erases files and folders (recursively). Links are removed without touching their target.</summary>
	public static Task<ShredResult> EraseAsync(IReadOnlyList<string> paths, int passes = 1, IProgress<ShredProgress>? progress = null, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(paths);
		ArgumentOutOfRangeException.ThrowIfLessThan(passes, 1);
		return Task.Run(() => Erase(paths, passes, progress, cancellationToken), cancellationToken);
	}

	private static ShredResult Erase(IReadOnlyList<string> paths, int passes, IProgress<ShredProgress>? progress, CancellationToken cancellationToken)
	{
		var files = new List<string>();
		var folders = new List<string>();
		var failures = new List<(string, string)>();
		foreach (var path in paths)
			Collect(path, files, folders, failures);

		var erased = 0;
		for (var i = 0; i < files.Count; i++)
		{
			cancellationToken.ThrowIfCancellationRequested();
			progress?.Report(new(i, files.Count, files[i]));
			try
			{
				EraseFile(files[i], passes, cancellationToken);
				erased++;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				failures.Add((files[i], ex.Message));
			}
		}

		// Deepest folders first, so that each one is empty when it is removed.
		var removed = 0;
		foreach (var folder in folders.OrderByDescending(f => f.Length))
		{
			try
			{
				Directory.Delete(RenameRandomly(folder));
				removed++;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				failures.Add((folder, ex.Message));
			}
		}

		progress?.Report(new(files.Count, files.Count, string.Empty));
		return new(erased, removed, failures);
	}

	private static void Collect(string path, List<string> files, List<string> folders, List<(string, string)> failures)
	{
		FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
		if (!info.Exists)
		{
			failures.Add((path, "Not found."));
			return;
		}

		// A link is deleted as such: its target belongs to someone else.
		if (info.LinkTarget is not null || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
		{
			try
			{
				if (info is DirectoryInfo)
					Directory.Delete(path);
				else
					File.Delete(path);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				failures.Add((path, ex.Message));
			}

			return;
		}

		if (info is FileInfo)
		{
			files.Add(path);
			return;
		}

		folders.Add(path);
		try
		{
			foreach (var child in Directory.EnumerateFileSystemEntries(path))
				Collect(child, files, folders, failures);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			failures.Add((path, ex.Message));
		}
	}

	private static void EraseFile(string path, int passes, CancellationToken cancellationToken)
	{
		var attributes = File.GetAttributes(path);
		if (attributes.HasFlag(FileAttributes.ReadOnly))
			File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);

		using (var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None, BufferSize, FileOptions.WriteThrough))
		{
			var length = stream.Length;
			var buffer = new byte[(int)Math.Min(BufferSize, Math.Max(length, 1))];
			for (var pass = 0; pass < passes; pass++)
			{
				stream.Position = 0;
				for (var written = 0L; written < length;)
				{
					cancellationToken.ThrowIfCancellationRequested();
					var count = (int)Math.Min(buffer.Length, length - written);
					RandomNumberGenerator.Fill(buffer.AsSpan(0, count));
					stream.Write(buffer, 0, count);
					written += count;
				}

				stream.Flush(true);
			}

			// The size and the name also say something about the file.
			stream.SetLength(0);
			stream.Flush(true);
		}

		File.Delete(RenameRandomly(path));
	}

	private static string RenameRandomly(string path)
	{
		var target = Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, Convert.ToHexString(RandomNumberGenerator.GetBytes(8)));
		if (Directory.Exists(path))
			Directory.Move(path, target);
		else
			File.Move(path, target);

		return target;
	}
}
