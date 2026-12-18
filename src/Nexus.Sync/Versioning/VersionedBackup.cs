// Copyright (c) NEXUS
// Licensed under the MIT License.

using Nexus.Sync.Sync;
using System.Text.Json;

namespace Nexus.Sync.Versioning;

/// <summary>A saved backup: a source folder copied into versions under a destination folder (disk, pCloud Drive, network).</summary>
public sealed record BackupJob : IStoredJob
{
	public Guid Id { get; init; } = Guid.NewGuid();

	public string Name { get; init; } = string.Empty;

	public string Source { get; init; } = string.Empty;

	public string Destination { get; init; } = string.Empty;

	/// <summary>Number of versions kept; the oldest are merged away.</summary>
	public int KeepVersions { get; init; } = 30;

	/// <summary>Minutes between automatic runs; 0 runs only on demand.</summary>
	public int IntervalMinutes { get; init; }

	public DateTime? LastRunUtc { get; init; }

	public string LastResult { get; init; } = string.Empty;

	public bool IsDue(DateTime nowUtc)
		=> IntervalMinutes > 0 && (LastRunUtc is not { } last || nowUtc - last >= TimeSpan.FromMinutes(IntervalMinutes));
}

/// <summary>One file of a version: where its content is stored.</summary>
public sealed record BackupFile(string Path, long Size, DateTime LastWriteUtc, string StoredIn);

/// <summary>Full list of the files of the source at the time of a version.</summary>
public sealed record BackupManifest(string Id, DateTime CreatedUtc, List<BackupFile> Files);

public sealed record BackupVersion(string Id, DateTime CreatedUtc, int FileCount, long TotalSize, int ChangedCount);

/// <summary>A distinct content of one file across the versions.</summary>
public sealed record FileVersion(string VersionId, DateTime CreatedUtc, long Size, DateTime LastWriteUtc);

public sealed record BackupResult(string? VersionId, int Changed, int Unchanged, int Pruned, IReadOnlyList<(string Path, string Error)> Failures);

/// <summary>
/// Versioned backup: each run stores only the files changed since the previous version, plus the full list of files,
/// so any version can be restored whole. Layout: Destination\yyyy-MM-dd_HH-mm-ss\manifest.json and data\...
/// </summary>
public static class VersionedBackup
{
	private const string ManifestName = "manifest.json";
	private const string DataFolder = "data";
	private const string PartialSuffix = ".partial";

	public static Task<BackupResult> RunAsync(string source, string destination, int keepVersions, IProgress<SyncProgress>? progress = null, CancellationToken cancellationToken = default)
		=> Task.Run(() => Run(source, destination, keepVersions, progress, cancellationToken), cancellationToken);

	private static BackupResult Run(string source, string destination, int keepVersions, IProgress<SyncProgress>? progress, CancellationToken cancellationToken)
	{
		if (!Directory.Exists(source))
			throw new DirectoryNotFoundException(source);

		var root = Path.GetFullPath(destination);
		if (IsInside(root, Path.GetFullPath(source)))
			throw new IOException("The backup destination is inside the source folder.");

		Directory.CreateDirectory(root);
		var previous = LoadManifests(root).LastOrDefault();
		var previousFiles = previous?.Files.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase) ?? [];

		var id = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
		while (Directory.Exists(Path.Combine(root, id)))
			id += "_1";

		var partial = Path.Combine(root, id + PartialSuffix);
		var files = new List<BackupFile>();
		var failures = new List<(string, string)>();
		var changed = 0;
		var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
		var sourceFiles = new DirectoryInfo(source).EnumerateFiles("*", options).ToList();
		for (var i = 0; i < sourceFiles.Count; i++)
		{
			cancellationToken.ThrowIfCancellationRequested();
			var file = sourceFiles[i];
			var relative = Path.GetRelativePath(source, file.FullName);
			progress?.Report(new(i, sourceFiles.Count, relative));

			if (previousFiles.TryGetValue(relative, out var old) && old.Size == file.Length && (old.LastWriteUtc - file.LastWriteTimeUtc).Duration() < TimeSpan.FromSeconds(2))
			{
				files.Add(old);
				continue;
			}

			try
			{
				var target = Path.Combine(partial, DataFolder, relative);
				Directory.CreateDirectory(Path.GetDirectoryName(target)!);
				File.Copy(file.FullName, target, true);
				File.SetLastWriteTimeUtc(target, file.LastWriteTimeUtc);
				files.Add(new(relative, file.Length, file.LastWriteTimeUtc, id));
				changed++;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				failures.Add((relative, ex.Message));

				// Still listed with its previous content, so a restore of this version is not missing it.
				if (old is not null)
					files.Add(old);
			}
		}

		var removed = previousFiles.Keys.Except(files.Select(f => f.Path), StringComparer.OrdinalIgnoreCase).Any();
		if (previous is not null && changed == 0 && !removed)
		{
			if (Directory.Exists(partial))
				Directory.Delete(partial, true);

			return new(null, 0, files.Count, Prune(root, keepVersions), failures);
		}

		Directory.CreateDirectory(partial);
		WriteManifest(Path.Combine(partial, ManifestName), new(id, DateTime.UtcNow, files));
		Directory.Move(partial, Path.Combine(root, id));
		progress?.Report(new(sourceFiles.Count, sourceFiles.Count, string.Empty));

		return new(id, changed, files.Count - changed, Prune(root, keepVersions), failures);
	}

	public static IReadOnlyList<BackupVersion> GetVersions(string destination)
		=> LoadManifests(Path.GetFullPath(destination))
			.Select(m => new BackupVersion(m.Id, m.CreatedUtc, m.Files.Count, m.Files.Sum(f => f.Size), m.Files.Count(f => f.StoredIn == m.Id)))
			.ToList();

	/// <summary>Distinct contents of one file, oldest first.</summary>
	public static IReadOnlyList<FileVersion> GetFileVersions(string destination, string relativePath)
	{
		var result = new List<FileVersion>();
		foreach (var manifest in LoadManifests(Path.GetFullPath(destination)))
		{
			var file = manifest.Files.FirstOrDefault(f => string.Equals(f.Path, relativePath, StringComparison.OrdinalIgnoreCase));
			if (file is not null && file.StoredIn == manifest.Id)
				result.Add(new(manifest.Id, manifest.CreatedUtc, file.Size, file.LastWriteUtc));
		}

		return result;
	}

	/// <summary>Copies the files of a version (all, or those under <paramref name="relativePath"/>) into <paramref name="target"/>.</summary>
	public static Task<int> RestoreAsync(string destination, string versionId, string target, string? relativePath = null, IProgress<SyncProgress>? progress = null, CancellationToken cancellationToken = default)
		=> Task.Run(() =>
		{
			var root = Path.GetFullPath(destination);
			var targetRoot = Path.GetFullPath(target);
			var manifest = ReadManifest(Path.Combine(root, versionId, ManifestName)) ?? throw new FileNotFoundException(versionId);
			var files = manifest.Files.Where(f => relativePath is null || string.Equals(f.Path, relativePath, StringComparison.OrdinalIgnoreCase) || IsInside(f.Path, relativePath)).ToList();
			for (var i = 0; i < files.Count; i++)
			{
				cancellationToken.ThrowIfCancellationRequested();
				var file = files[i];
				progress?.Report(new(i, files.Count, file.Path));
				// The manifest lives on the backup drive, which others may write: it must not lead outside either folder
				var output = Path.GetFullPath(Path.Combine(targetRoot, file.Path));
				var stored = Path.GetFullPath(Path.Combine(root, file.StoredIn, DataFolder, file.Path));
				if (!IsInside(output, targetRoot) || string.Equals(output.TrimEnd('\\', '/'), targetRoot.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase) || !IsInside(stored, root))
					throw new InvalidDataException($"Unsafe path in backup manifest: {file.Path}");

				Directory.CreateDirectory(Path.GetDirectoryName(output)!);
				File.Copy(stored, output, true);
				File.SetLastWriteTimeUtc(output, file.LastWriteUtc);
			}

			return files.Count;
		}, cancellationToken);

	/// <summary>Path of the stored content of a file of a version.</summary>
	public static string GetStoredPath(string destination, FileVersion version, string relativePath)
		=> Path.Combine(Path.GetFullPath(destination), version.VersionId, DataFolder, relativePath);

	/// <summary>Merges the oldest versions into the next one until <paramref name="keep"/> remain.</summary>
	private static int Prune(string root, int keep)
	{
		var manifests = LoadManifests(root);
		var pruned = 0;
		while (keep > 0 && manifests.Count > keep)
		{
			var oldest = manifests[0];
			var next = manifests[1];

			// Contents still used by later versions move into the next version.
			var used = manifests.Skip(1).SelectMany(m => m.Files).Where(f => f.StoredIn == oldest.Id).DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
			foreach (var file in used)
			{
				var from = Path.Combine(root, oldest.Id, DataFolder, file.Path);
				var to = Path.Combine(root, next.Id, DataFolder, file.Path);
				Directory.CreateDirectory(Path.GetDirectoryName(to)!);
				if (File.Exists(from))
					File.Move(from, to, true);
			}

			foreach (var manifest in manifests.Skip(1))
			{
				var updated = manifest.Files.Select(f => f.StoredIn == oldest.Id ? f with { StoredIn = next.Id } : f).ToList();
				if (!updated.SequenceEqual(manifest.Files))
					WriteManifest(Path.Combine(root, manifest.Id, ManifestName), manifest with { Files = updated });
			}

			Directory.Delete(Path.Combine(root, oldest.Id), true);
			manifests = LoadManifests(root);
			pruned++;
		}

		return pruned;
	}

	private static List<BackupManifest> LoadManifests(string root)
	{
		if (!Directory.Exists(root))
			return [];

		return Directory.EnumerateDirectories(root)
			.Where(dir => !dir.EndsWith(PartialSuffix, StringComparison.OrdinalIgnoreCase))
			.Select(dir => ReadManifest(Path.Combine(dir, ManifestName)))
			.OfType<BackupManifest>()
			.OrderBy(m => m.CreatedUtc)
			.ToList();
	}

	private static BackupManifest? ReadManifest(string path)
	{
		try
		{
			return File.Exists(path) ? JsonSerializer.Deserialize(File.ReadAllText(path), SyncJsonContext.Default.BackupManifest) : null;
		}
		catch (JsonException)
		{
			return null;
		}
	}

	private static void WriteManifest(string path, BackupManifest manifest)
	{
		var temporary = path + ".tmp";
		File.WriteAllText(temporary, JsonSerializer.Serialize(manifest, SyncJsonContext.Default.BackupManifest));
		File.Move(temporary, path, true);
	}

	/// <summary>True when <paramref name="path"/> is <paramref name="folder"/> or inside it.</summary>
	private static bool IsInside(string path, string folder)
	{
		var f = folder.TrimEnd('\\', '/');
		return string.Equals(path.TrimEnd('\\', '/'), f, StringComparison.OrdinalIgnoreCase)
			|| path.StartsWith(f + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
			|| path.StartsWith(f + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
	}
}

/// <summary>Saves the backup jobs.</summary>
public sealed class BackupJobStore(string path) : JobStore<BackupJob>(path, SyncJsonContext.Default.ListBackupJob)
{
}
