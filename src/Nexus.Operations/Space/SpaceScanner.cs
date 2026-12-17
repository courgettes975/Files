// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Operations.Space
{
	/// <summary>
	/// Measures how much space each folder and file takes under a root folder.
	/// </summary>
	public static class SpaceScanner
	{
		private static readonly EnumerationOptions Options = new()
		{
			IgnoreInaccessible = true,
			AttributesToSkip = FileAttributes.ReparsePoint,
			RecurseSubdirectories = false,
			ReturnSpecialDirectories = false,
		};

		/// <summary>Scans a folder. Links and junctions are not followed, so nothing is counted twice.</summary>
		/// <param name="keepFiles">Keep file nodes in the tree; folders are always kept.</param>
		public static Task<SpaceNode> ScanAsync(string root, IProgress<ScanProgress>? progress = null, bool keepFiles = true, CancellationToken cancellationToken = default)
			=> Task.Run(() => Scan(root, progress, keepFiles, cancellationToken), cancellationToken);

		public static SpaceNode Scan(string root, IProgress<ScanProgress>? progress = null, bool keepFiles = true, CancellationToken cancellationToken = default)
		{
			var full = System.IO.Path.GetFullPath(root);
			var node = new SpaceNode(full, NameOf(full), true, null);
			var state = new State(progress);
			Visit(node, keepFiles, state, cancellationToken);
			progress?.Report(new ScanProgress(state.Files, state.Bytes, full));
			return node;
		}

		/// <summary>The largest files of a tree, largest first.</summary>
		public static IReadOnlyList<SpaceNode> LargestFiles(SpaceNode root, int count)
		{
			var queue = new PriorityQueue<SpaceNode, long>();
			var stack = new Stack<SpaceNode>();
			stack.Push(root);
			while (stack.Count > 0)
			{
				foreach (var child in stack.Pop().Children)
				{
					if (child.IsFolder)
					{
						stack.Push(child);
						continue;
					}

					queue.Enqueue(child, child.Size);
					if (queue.Count > count)
						queue.Dequeue();
				}
			}

			var result = new List<SpaceNode>(queue.Count);
			while (queue.Count > 0)
				result.Add(queue.Dequeue());

			result.Reverse();
			return result;
		}

		private static void Visit(SpaceNode folder, bool keepFiles, State state, CancellationToken cancellationToken)
		{
			cancellationToken.ThrowIfCancellationRequested();
			DirectoryInfo info = new(folder.Path);
			IEnumerable<FileSystemInfo> entries;
			try
			{
				entries = info.EnumerateFileSystemInfos("*", Options).ToList();
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
			{
				folder.Errors++;
				return;
			}

			foreach (var entry in entries)
			{
				if (entry is DirectoryInfo directory)
				{
					var child = new SpaceNode(directory.FullName, directory.Name, true, folder);
					Visit(child, keepFiles, state, cancellationToken);
					folder.Size += child.Size;
					folder.FileCount += child.FileCount;
					folder.Errors += child.Errors;
					folder.Add(child);
				}
				else if (entry is FileInfo file)
				{
					long length;
					try
					{
						length = file.Length;
					}
					catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
					{
						folder.Errors++;
						continue;
					}

					folder.Size += length;
					folder.FileCount++;
					if (keepFiles)
						folder.Add(new SpaceNode(file.FullName, file.Name, false, folder) { Size = length, FileCount = 1 });

					state.Files++;
					state.Bytes += length;
				}
			}

			folder.Sort();
			state.Report(folder.Path);
		}

		private static string NameOf(string path)
			=> System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } name ? name : path;

		private sealed class State(IProgress<ScanProgress>? progress)
		{
			private long _lastReport = Environment.TickCount64;

			public long Files;
			public long Bytes;

			public void Report(string folder)
			{
				var now = Environment.TickCount64;
				if (progress is null || now - _lastReport < 150)
					return;

				_lastReport = now;
				progress.Report(new ScanProgress(Files, Bytes, folder));
			}
		}
	}
}
