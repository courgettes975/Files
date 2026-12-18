// Copyright (c) NEXUS
// Licensed under the MIT License.

using Nexus.Network.Transfer;

namespace Nexus.Cloud.Remote;

/// <param name="CurrentName">File being copied.</param>
/// <param name="TotalBytes">Size of all files; 0 when unknown.</param>
public sealed record RemoteTransferProgress(string CurrentName, int FilesDone, int FilesTotal, long BytesDone, long TotalBytes)
{
	public double Percent
		=> TotalBytes > 0 ? Math.Min(100, BytesDone * 100.0 / TotalBytes) : FilesTotal > 0 ? FilesDone * 100.0 / FilesTotal : 0;
}

/// <summary>
/// Copies files and folders between this computer and a server. Existing files are never replaced: a free name
/// ("name (2).ext") is used instead.
/// </summary>
public static class RemoteTransfer
{
	private static readonly char[] InvalidLocalChars = ['<', '>', ':', '"', '|', '?', '*', '\\', '/'];

	/// <summary>Deepest folder level downloaded; a server link that points to a parent folder would otherwise loop.</summary>
	public const int MaxDepth = 64;

	/// <returns>Paths of the files and folders created in <paramref name="localFolder"/>, one per entry.</returns>
	public static async Task<IReadOnlyList<string>> DownloadAsync(
		IRemoteFileSystem fileSystem,
		IEnumerable<RemoteEntry> entries,
		string localFolder,
		IProgress<RemoteTransferProgress>? progress = null,
		CancellationToken cancellationToken = default)
	{
		Directory.CreateDirectory(localFolder);

		// Lists everything first, to know the total size.
		var created = new List<string>();
		var files = new List<(RemoteEntry Entry, string LocalPath)>();
		foreach (var entry in entries)
		{
			var localPath = TransferPaths.GetAvailablePath(Path.Combine(localFolder, ToLocalName(entry.Name)));
			created.Add(localPath);
			if (entry.IsDirectory)
				await PlanDownloadAsync(fileSystem, entry, localPath, files, 0, cancellationToken).ConfigureAwait(false);
			else
				files.Add((entry, localPath));
		}

		var totalBytes = files.Sum(file => Math.Max(0, file.Entry.Size));
		long doneBytes = 0;
		for (var i = 0; i < files.Count; i++)
		{
			var (entry, localPath) = files[i];
			var done = doneBytes;
			var index = i;
			var fileProgress = progress is null ? null : new InlineProgress<long>(bytes =>
				progress.Report(new RemoteTransferProgress(entry.Name, index, files.Count, done + bytes, totalBytes)));

			var partial = localPath + ".nexuspart";
			try
			{
				await using (var stream = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
					await fileSystem.DownloadAsync(entry.Path, stream, fileProgress, cancellationToken).ConfigureAwait(false);

				File.Move(partial, TransferPaths.GetAvailablePath(localPath));
			}
			finally
			{
				File.Delete(partial);
			}

			doneBytes += Math.Max(0, entry.Size);
			progress?.Report(new RemoteTransferProgress(entry.Name, i + 1, files.Count, doneBytes, totalBytes));
		}

		return created;
	}

	/// <returns>Remote paths of the files and folders created in <paramref name="remoteFolder"/>, one per local path.</returns>
	public static async Task<IReadOnlyList<string>> UploadAsync(
		IRemoteFileSystem fileSystem,
		IEnumerable<string> localPaths,
		string remoteFolder,
		IProgress<RemoteTransferProgress>? progress = null,
		CancellationToken cancellationToken = default)
	{
		var folder = RemotePath.Normalize(remoteFolder);
		var existing = (await fileSystem.ListAsync(folder, cancellationToken).ConfigureAwait(false))
			.Select(entry => entry.Name)
			.ToHashSet(StringComparer.OrdinalIgnoreCase);

		var created = new List<string>();
		var folders = new List<string>();
		var files = new List<(string LocalPath, string RemotePath, long Size)>();
		foreach (var localPath in localPaths.Select(Path.GetFullPath))
		{
			var name = GetAvailableName(Path.GetFileName(Path.TrimEndingDirectorySeparator(localPath)), existing);
			existing.Add(name);
			var remotePath = RemotePath.Combine(folder, name);
			created.Add(remotePath);

			if (Directory.Exists(localPath))
			{
				folders.Add(remotePath);
				foreach (var directory in Directory.EnumerateDirectories(localPath, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
					folders.Add(RemotePath.Combine(remotePath, Path.GetRelativePath(localPath, directory)));

				foreach (var file in Directory.EnumerateFiles(localPath, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
					files.Add((file, RemotePath.Combine(remotePath, Path.GetRelativePath(localPath, file)), new FileInfo(file).Length));
			}
			else if (File.Exists(localPath))
			{
				files.Add((localPath, remotePath, new FileInfo(localPath).Length));
			}
			else
			{
				throw new FileNotFoundException(null, localPath);
			}
		}

		foreach (var remotePath in folders)
			await fileSystem.CreateDirectoryAsync(remotePath, cancellationToken).ConfigureAwait(false);

		var totalBytes = files.Sum(file => file.Size);
		long doneBytes = 0;
		for (var i = 0; i < files.Count; i++)
		{
			var (localPath, remotePath, size) = files[i];
			var name = Path.GetFileName(localPath);
			var done = doneBytes;
			var index = i;
			var fileProgress = progress is null ? null : new InlineProgress<long>(bytes =>
				progress.Report(new RemoteTransferProgress(name, index, files.Count, done + bytes, totalBytes)));

			await using (var stream = new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
				await fileSystem.UploadAsync(stream, remotePath, fileProgress, cancellationToken).ConfigureAwait(false);

			doneBytes += size;
			progress?.Report(new RemoteTransferProgress(name, i + 1, files.Count, doneBytes, totalBytes));
		}

		return created;
	}

	/// <summary>Replaces the characters Windows refuses in file names.</summary>
	public static string ToLocalName(string remoteName)
	{
		var chars = remoteName.Select(c => c < 32 || Array.IndexOf(InvalidLocalChars, c) >= 0 ? '_' : c).ToArray();
		var name = new string(chars).TrimEnd('.', ' ');
		if (string.IsNullOrEmpty(name))
			return "_";

		return TransferPaths.IsReservedName(name) ? "_" + name : name;
	}

	/// <summary>Returns <paramref name="name"/>, or "name (2).ext"... when the folder already has it.</summary>
	public static string GetAvailableName(string name, ISet<string> existingNames)
	{
		if (!existingNames.Contains(name))
			return name;

		var stem = Path.GetFileNameWithoutExtension(name);
		var extension = Path.GetExtension(name);
		for (var i = 2; ; i++)
		{
			var candidate = $"{stem} ({i}){extension}";
			if (!existingNames.Contains(candidate))
				return candidate;
		}
	}

	private static async Task PlanDownloadAsync(
		IRemoteFileSystem fileSystem,
		RemoteEntry folder,
		string localFolder,
		List<(RemoteEntry, string)> files,
		int depth,
		CancellationToken cancellationToken)
	{
		if (depth >= MaxDepth)
			throw new IOException($"Folder tree deeper than {MaxDepth} levels: {folder.Path}");

		Directory.CreateDirectory(localFolder);
		foreach (var child in await fileSystem.ListAsync(folder.Path, cancellationToken).ConfigureAwait(false))
		{
			var localPath = Path.Combine(localFolder, ToLocalName(child.Name));
			if (child.IsDirectory)
				await PlanDownloadAsync(fileSystem, child, localPath, files, depth + 1, cancellationToken).ConfigureAwait(false);
			else
				files.Add((child, localPath));
		}
	}

	private sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
	{
		public void Report(T value)
			=> report(value);
	}
}
