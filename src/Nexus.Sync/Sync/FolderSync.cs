// Copyright (c) NEXUS
// Licensed under the MIT License.

using Nexus.Sync.Compare;

namespace Nexus.Sync.Sync;

public enum SyncMode
{
	/// <summary>The right side becomes an exact copy of the left side; extra items go to the sync trash folder.</summary>
	Mirror,
	/// <summary>New and newer files are copied from left to right; nothing is deleted.</summary>
	Update,
	/// <summary>New and newer files are copied both ways; nothing is deleted.</summary>
	TwoWay,
}

public enum SyncActionKind
{
	CopyToRight,
	CopyToLeft,
	/// <summary>Moved to the sync trash folder of the right side.</summary>
	DeleteRight,
	/// <summary>Both sides changed or differ in type: left untouched, reported.</summary>
	Conflict,
}

public sealed record SyncAction(SyncActionKind Kind, string RelativePath, bool IsFolder, long Size);

public sealed record SyncProgress(int Done, int Total, string RelativePath);

public sealed record SyncResult(int Copied, int Deleted, IReadOnlyList<string> Conflicts, IReadOnlyList<(string Path, string Error)> Failures)
{
	public bool Succeeded
		=> Failures.Count == 0;
}

/// <summary>
/// Plans and runs the synchronisation of two folders (local, network share or UNC path of another PC).
/// </summary>
public static class FolderSync
{
	/// <summary>Folder created at the root of the right side; deleted items are moved there instead of being erased.</summary>
	public const string TrashFolderName = ".nexus-sync-trash";

	private const string TemporarySuffix = ".nexus-sync-tmp";

	public static async Task<IReadOnlyList<SyncAction>> PlanAsync(string left, string right, SyncMode mode, bool compareContent = false, CancellationToken cancellationToken = default)
	{
		if (!Directory.Exists(left))
			throw new DirectoryNotFoundException(left);

		Directory.CreateDirectory(right);
		var options = new CompareOptions { CompareContent = compareContent, IncludeSame = false, ExcludedNames = [TrashFolderName] };
		var entries = await FolderComparer.CompareAsync(left, right, options, cancellationToken);
		return Plan(entries, mode);
	}

	/// <summary>Turns comparison entries into actions, parents before children.</summary>
	public static IReadOnlyList<SyncAction> Plan(IReadOnlyList<CompareEntry> entries, SyncMode mode)
	{
		var actions = new List<SyncAction>();
		foreach (var entry in entries)
		{
			if (entry.RelativePath.EndsWith(TemporarySuffix, StringComparison.OrdinalIgnoreCase))
				continue;

			var kind = GetKind(entry.Status, mode);
			if (kind is { } value)
				actions.Add(new(value, entry.RelativePath, entry.IsFolder, (entry.Left ?? entry.Right)!.Size));
		}

		return actions;
	}

	private static SyncActionKind? GetKind(CompareStatus status, SyncMode mode)
		=> (status, mode) switch
		{
			(CompareStatus.LeftOnly or CompareStatus.LeftNewer, _) => SyncActionKind.CopyToRight,
			(CompareStatus.RightOnly, SyncMode.Mirror) => SyncActionKind.DeleteRight,
			(CompareStatus.RightOnly or CompareStatus.RightNewer, SyncMode.TwoWay) => SyncActionKind.CopyToLeft,
			(CompareStatus.RightNewer or CompareStatus.Different, SyncMode.Mirror) => SyncActionKind.CopyToRight,
			(CompareStatus.RightNewer or CompareStatus.Different or CompareStatus.TypeMismatch, SyncMode.Update) => SyncActionKind.Conflict,
			(CompareStatus.Different or CompareStatus.TypeMismatch, SyncMode.TwoWay) => SyncActionKind.Conflict,
			(CompareStatus.TypeMismatch, SyncMode.Mirror) => SyncActionKind.DeleteRight,
			_ => null,
		};

	public static Task<SyncResult> RunAsync(string left, string right, IReadOnlyList<SyncAction> actions, IProgress<SyncProgress>? progress = null, CancellationToken cancellationToken = default)
		=> Task.Run(() => Run(left, right, actions, progress, cancellationToken), cancellationToken);

	/// <summary>Plans then runs in one call (scheduled jobs).</summary>
	public static async Task<SyncResult> SyncAsync(string left, string right, SyncMode mode, bool compareContent = false, IProgress<SyncProgress>? progress = null, CancellationToken cancellationToken = default)
	{
		var actions = await PlanAsync(left, right, mode, compareContent, cancellationToken);
		return await RunAsync(left, right, actions, progress, cancellationToken);
	}

	private static SyncResult Run(string left, string right, IReadOnlyList<SyncAction> actions, IProgress<SyncProgress>? progress, CancellationToken cancellationToken)
	{
		var copied = 0;
		var deleted = 0;
		var conflicts = new List<string>();
		var failures = new List<(string, string)>();
		var trash = Path.Combine(right, TrashFolderName, DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss"));
		var deletedFolders = new List<string>();
		var done = 0;

		// A type mismatch in mirror mode: delete the right item first, then copy the left one.
		var ordered = actions.Where(a => a.Kind == SyncActionKind.DeleteRight).Concat(actions.Where(a => a.Kind != SyncActionKind.DeleteRight)).ToList();
		var mismatches = actions.Where(a => a.Kind == SyncActionKind.DeleteRight).Select(a => a.RelativePath)
			.Where(path => Path.Exists(Path.Combine(left, path))).ToList();
		foreach (var path in mismatches)
			ordered.Add(new(SyncActionKind.CopyToRight, path, Directory.Exists(Path.Combine(left, path)), 0));

		foreach (var action in ordered)
		{
			cancellationToken.ThrowIfCancellationRequested();
			progress?.Report(new(done++, ordered.Count, action.RelativePath));
			try
			{
				switch (action.Kind)
				{
					case SyncActionKind.CopyToRight:
						Copy(Path.Combine(left, action.RelativePath), Path.Combine(right, action.RelativePath), action.IsFolder);
						copied++;
						break;
					case SyncActionKind.CopyToLeft:
						Copy(Path.Combine(right, action.RelativePath), Path.Combine(left, action.RelativePath), action.IsFolder);
						copied++;
						break;
					case SyncActionKind.DeleteRight:
						// Already moved with its parent folder.
						if (deletedFolders.Any(folder => IsUnder(action.RelativePath, folder)))
							break;

						MoveToTrash(Path.Combine(right, action.RelativePath), Path.Combine(trash, action.RelativePath));
						if (action.IsFolder)
							deletedFolders.Add(action.RelativePath);
						deleted++;
						break;
					case SyncActionKind.Conflict:
						conflicts.Add(action.RelativePath);
						break;
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				failures.Add((action.RelativePath, ex.Message));
			}
		}

		progress?.Report(new(ordered.Count, ordered.Count, string.Empty));
		return new(copied, deleted, conflicts, failures);
	}

	private static bool IsUnder(string path, string folder)
		=> path.Length > folder.Length
		&& path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
		&& path[folder.Length] is '\\' or '/';

	/// <summary>Copies through a temporary file, so an interrupted copy never leaves a truncated file; keeps the date.</summary>
	private static void Copy(string source, string target, bool isFolder)
	{
		if (isFolder)
		{
			Directory.CreateDirectory(target);
			return;
		}

		Directory.CreateDirectory(Path.GetDirectoryName(target)!);
		var temporary = target + TemporarySuffix;
		try
		{
			File.Copy(source, temporary, true);
			File.SetLastWriteTimeUtc(temporary, File.GetLastWriteTimeUtc(source));
			if (File.Exists(target))
				File.SetAttributes(target, FileAttributes.Normal);
			File.Move(temporary, target, true);
		}
		finally
		{
			if (File.Exists(temporary))
				File.Delete(temporary);
		}
	}

	private static void MoveToTrash(string path, string trashPath)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(trashPath)!);
		if (Directory.Exists(path))
			Directory.Move(path, trashPath);
		else if (File.Exists(path))
			File.Move(path, trashPath);
	}
}
