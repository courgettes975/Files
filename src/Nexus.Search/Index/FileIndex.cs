// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Text;

namespace Nexus.Search.Index;

/// <summary>
/// Index of the names of files and folders under a few root folders, kept in memory for instant search.
/// It is saved to disk, so that search works at once on the next start, and kept up to date by file system watchers.
/// </summary>
public sealed class FileIndex : IDisposable
{
	private const int FormatVersion = 1;
	private static readonly byte[] Magic = "NXIX"u8.ToArray();
	private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase)
	{
		".git", "node_modules", "$RECYCLE.BIN", "System Volume Information",
	};

	private readonly Lock _lock = new();
	private readonly string? _filePath;
	private readonly List<FileSystemWatcher> _watchers = [];
	private Store _store = new();
	private List<string> _roots = [];
	private List<Action>? _pendingChanges;
	private bool _isDirty;

	/// <param name="filePath">File where the index is saved, or null to keep it in memory only.</param>
	public FileIndex(string? filePath)
	{
		_filePath = filePath;
	}

	/// <summary>Raised on a background thread after a rebuild or a change.</summary>
	public event EventHandler? Changed;

	public IReadOnlyList<string> Roots
	{
		get
		{
			lock (_lock)
				return _roots.ToList();
		}
	}

	public int Count
	{
		get
		{
			lock (_lock)
				return _store.LiveCount;
		}
	}

	/// <summary>True when changes were missed (too many at once): a rebuild is needed.</summary>
	public bool IsStale { get; private set; }

	public DateTime? LastBuiltUtc { get; private set; }

	public bool IsBuilding { get; private set; }

	/// <summary>Loads the saved index. Returns false when there is none or it cannot be read.</summary>
	public bool Load()
	{
		if (_filePath is null || !File.Exists(_filePath))
			return false;

		try
		{
			using var stream = File.OpenRead(_filePath);
			using var reader = new BinaryReader(stream, Encoding.UTF8);
			if (!reader.ReadBytes(Magic.Length).AsSpan().SequenceEqual(Magic) || reader.ReadInt32() != FormatVersion)
				return false;

			var builtUtc = new DateTime(reader.ReadInt64(), DateTimeKind.Utc);
			var roots = ReadStrings(reader);
			var store = new Store();
			foreach (var folder in ReadStrings(reader))
				store.AddFolder(folder);

			var count = reader.ReadInt32();
			for (var i = 0; i < count; i++)
			{
				var folder = reader.ReadInt32();
				var name = reader.ReadString();
				var size = reader.ReadInt64();
				var ticks = reader.ReadInt64();
				var isDirectory = reader.ReadBoolean();
				store.Add(folder, name, isDirectory, size, ticks);
			}

			lock (_lock)
			{
				_store = store;
				_roots = roots;
				_isDirty = false;
			}

			LastBuiltUtc = builtUtc;
			Changed?.Invoke(this, EventArgs.Empty);
			return true;
		}
		catch (Exception ex) when (ex is IOException or EndOfStreamException or ArgumentException or FormatException or UnauthorizedAccessException)
		{
			return false;
		}
	}

	/// <summary>Writes the index to disk if it changed. Atomic.</summary>
	public void Save()
	{
		if (_filePath is null)
			return;

		var temporary = _filePath + ".tmp";
		Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
		lock (_lock)
		{
			if (!_isDirty && File.Exists(_filePath))
				return;

			using (var stream = File.Create(temporary))
			using (var writer = new BinaryWriter(stream, Encoding.UTF8))
			{
				writer.Write(Magic);
				writer.Write(FormatVersion);
				writer.Write((LastBuiltUtc ?? DateTime.UtcNow).Ticks);
				WriteStrings(writer, _roots);
				_store.Write(writer);
			}

			File.Move(temporary, _filePath, overwrite: true);
			_isDirty = false;
		}
	}

	/// <summary>Scans the roots again and replaces the index. Starts watching the roots for changes.</summary>
	public async Task RebuildAsync(IEnumerable<string> roots, CancellationToken cancellationToken = default)
	{
		var rootList = roots
			.Select(root => Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)))
			.Where(Directory.Exists)
			.Distinct(StringComparer.OrdinalIgnoreCase)
			.ToList();

		// Changes seen during the scan are applied after it.
		lock (_lock)
		{
			_roots = rootList;
			_pendingChanges = [];
		}

		IsBuilding = true;
		StartWatching(rootList);
		try
		{
			var store = await Task.Run(() => Scan(rootList, cancellationToken), cancellationToken).ConfigureAwait(false);
			lock (_lock)
			{
				_store = store;
				var pending = _pendingChanges ?? [];
				_pendingChanges = null;
				foreach (var change in pending)
					change();

				_isDirty = true;
			}

			LastBuiltUtc = DateTime.UtcNow;
			IsStale = false;
		}
		finally
		{
			lock (_lock)
				_pendingChanges = null;

			IsBuilding = false;
		}

		Changed?.Invoke(this, EventArgs.Empty);
	}

	/// <summary>Finds the items whose name matches the query, best matches first.</summary>
	public IReadOnlyList<IndexedItem> Search(SearchQuery query, int maxResults = 300)
	{
		if (query.IsEmpty)
			return [];

		lock (_lock)
		{
			var matches = new List<(int Index, int Score)>();
			for (var i = 0; i < _store.Count; i++)
			{
				if (_store.IsDeleted(i) || !MatchesFilters(query, i))
					continue;

				var folded = _store.Folded(i);
				var score = 0;
				var matched = true;
				foreach (var word in query.Words)
				{
					var position = folded.IndexOf(word, StringComparison.Ordinal);
					if (position < 0)
					{
						matched = false;
						break;
					}

					score += position == 0 ? 0 : IsWordStart(folded, position) ? 1 : 3;
				}

				if (!matched)
					continue;

				if (query.Words.Count > 0 && folded.Length == query.Words.Sum(word => word.Length) + query.Words.Count - 1)
					score -= 2;

				matches.Add((i, score));
			}

			return matches
				.OrderBy(match => match.Score)
				.ThenByDescending(match => _store.IsDirectory(match.Index))
				.ThenBy(match => _store.Name(match.Index).Length)
				.ThenByDescending(match => _store.Ticks(match.Index))
				.Take(maxResults)
				.Select(match => _store.ToItem(match.Index))
				.ToList();
		}
	}

	/// <summary>Files that pass the query's filters (extension, folder words), for the search in content. Names are not checked.</summary>
	public IReadOnlyList<IndexedItem> FilesMatchingFilters(SearchQuery query)
	{
		lock (_lock)
		{
			var result = new List<IndexedItem>();
			for (var i = 0; i < _store.Count; i++)
			{
				if (!_store.IsDeleted(i) && !_store.IsDirectory(i) && MatchesFilters(query, i))
					result.Add(_store.ToItem(i));
			}

			return result;
		}
	}

	public void Dispose()
	{
		StopWatching();
	}

	private bool MatchesFilters(SearchQuery query, int index)
	{
		if (query.FoldersOnly is { } foldersOnly && _store.IsDirectory(index) != foldersOnly)
			return false;

		if (query.Extensions.Count > 0)
		{
			if (_store.IsDirectory(index))
				return false;

			var folded = _store.Folded(index);
			var dot = folded.LastIndexOf('.');
			if (dot < 0 || !query.Extensions.Contains(folded[dot..]))
				return false;
		}

		if (query.PathWords.Count > 0)
		{
			var path = SearchText.Fold(_store.FolderPath(index) + "\\" + _store.Name(index)).Replace('/', '\\');
			if (query.PathWords.Any(word => !path.Contains(word, StringComparison.Ordinal)))
				return false;
		}

		return true;
	}

	private static bool IsWordStart(string text, int position)
	{
		var previous = text[position - 1];
		return !char.IsLetterOrDigit(previous);
	}

	private static Store Scan(List<string> roots, CancellationToken cancellationToken)
	{
		var store = new Store();
		var options = new EnumerationOptions
		{
			IgnoreInaccessible = true,
			RecurseSubdirectories = false,
			AttributesToSkip = FileAttributes.System | FileAttributes.Offline,
			ReturnSpecialDirectories = false,
		};

		var pending = new Stack<string>(roots);
		while (pending.Count > 0)
		{
			cancellationToken.ThrowIfCancellationRequested();
			var folder = pending.Pop();
			var folderId = store.AddFolder(folder);
			try
			{
				foreach (var info in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", options))
				{
					if (info is DirectoryInfo directory)
					{
						if (SkippedFolders.Contains(directory.Name))
							continue;

						store.Add(folderId, directory.Name, true, -1, directory.LastWriteTimeUtc.Ticks);

						// Junctions and links could make loops.
						if ((directory.Attributes & FileAttributes.ReparsePoint) == 0)
							pending.Push(directory.FullName);
					}
					else if (info is FileInfo file)
					{
						store.Add(folderId, file.Name, false, file.Length, file.LastWriteTimeUtc.Ticks);
					}
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
			{
				// Folder removed or not readable: skipped.
			}
		}

		return store;
	}

	private void StartWatching(List<string> roots)
	{
		StopWatching();
		foreach (var root in roots)
		{
			try
			{
				var watcher = new FileSystemWatcher(root)
				{
					IncludeSubdirectories = true,
					NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
					InternalBufferSize = 64 * 1024,
				};
				watcher.Created += (_, e) => OnChange(() => Upsert(e.FullPath));
				watcher.Changed += (_, e) => OnChange(() => Upsert(e.FullPath));
				watcher.Deleted += (_, e) => OnChange(() => Remove(e.FullPath));
				watcher.Renamed += (_, e) => OnChange(() =>
				{
					Remove(e.OldFullPath);
					Upsert(e.FullPath);
				});
				watcher.Error += (_, _) => IsStale = true;
				watcher.EnableRaisingEvents = true;
				_watchers.Add(watcher);
			}
			catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
			{
				// Watching is not available there: the index is refreshed by the next rebuild only.
			}
		}
	}

	private void StopWatching()
	{
		foreach (var watcher in _watchers)
			watcher.Dispose();

		_watchers.Clear();
	}

	private void OnChange(Action change)
	{
		lock (_lock)
		{
			if (_pendingChanges is not null)
			{
				_pendingChanges.Add(change);
				return;
			}

			change();
			_isDirty = true;
		}

		Changed?.Invoke(this, EventArgs.Empty);
	}

	// Called under the lock.
	private void Upsert(string path)
	{
		var folder = Path.GetDirectoryName(path);
		var name = Path.GetFileName(path);
		if (folder is null || string.IsNullOrEmpty(name) || IsSkipped(path))
			return;

		FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
		if (!info.Exists)
			return;

		var isDirectory = info is DirectoryInfo;
		var folderId = _store.AddFolder(folder);
		_store.Set(folderId, name, isDirectory, isDirectory ? -1 : ((FileInfo)info).Length, info.LastWriteTimeUtc.Ticks);

		// A folder moved into a root brings its content.
		if (isDirectory && _store.FolderIsEmpty(path))
		{
			foreach (var (childFolder, child) in Scan([path], CancellationToken.None).Enumerate())
				_store.Set(_store.AddFolder(childFolder), child.Name, child.IsDirectory, child.Size, child.Ticks);
		}
	}

	// Called under the lock.
	private void Remove(string path)
	{
		var folder = Path.GetDirectoryName(path);
		if (folder is null)
			return;

		_store.Remove(folder, Path.GetFileName(path));
		_store.RemoveTree(path);
	}

	private bool IsSkipped(string path)
		=> path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(SkippedFolders.Contains);

	private static List<string> ReadStrings(BinaryReader reader)
	{
		var count = reader.ReadInt32();
		var list = new List<string>(count);
		for (var i = 0; i < count; i++)
			list.Add(reader.ReadString());

		return list;
	}

	private static void WriteStrings(BinaryWriter writer, IReadOnlyList<string> strings)
	{
		writer.Write(strings.Count);
		foreach (var value in strings)
			writer.Write(value);
	}

	/// <summary>Entries stored column by column, with folder paths shared.</summary>
	private sealed class Store
	{
		private readonly List<string> _folders = [];
		private readonly Dictionary<string, int> _folderIds = new(StringComparer.OrdinalIgnoreCase);
		private readonly List<int> _folderOf = [];
		private readonly List<string> _names = [];
		private readonly List<string> _folded = [];
		private readonly List<long> _sizes = [];
		private readonly List<long> _ticks = [];
		private readonly List<bool> _isDirectory = [];
		private readonly List<bool> _deleted = [];
		private readonly Dictionary<(int, string), int> _byName = new(new KeyComparer());
		private int _deletedCount;

		/// <summary>Number of slots, deleted ones included.</summary>
		public int Count
			=> _names.Count;

		public int AddFolder(string path)
		{
			if (_folderIds.TryGetValue(path, out var id))
				return id;

			id = _folders.Count;
			_folders.Add(path);
			_folderIds[path] = id;
			return id;
		}

		public void Add(int folder, string name, bool isDirectory, long size, long ticks)
		{
			_byName[(folder, name)] = _names.Count;
			_folderOf.Add(folder);
			_names.Add(name);
			_folded.Add(SearchText.Fold(name));
			_sizes.Add(size);
			_ticks.Add(ticks);
			_isDirectory.Add(isDirectory);
			_deleted.Add(false);
		}

		public void Set(int folder, string name, bool isDirectory, long size, long ticks)
		{
			if (_byName.TryGetValue((folder, name), out var index))
			{
				if (_deleted[index])
				{
					_deleted[index] = false;
					_deletedCount--;
				}

				_names[index] = name;
				_folded[index] = SearchText.Fold(name);
				_sizes[index] = size;
				_ticks[index] = ticks;
				_isDirectory[index] = isDirectory;
				return;
			}

			Add(folder, name, isDirectory, size, ticks);
		}

		public void Remove(string folder, string name)
		{
			if (_folderIds.TryGetValue(folder, out var folderId) && _byName.TryGetValue((folderId, name), out var index) && !_deleted[index])
			{
				_deleted[index] = true;
				_deletedCount++;
			}
		}

		/// <summary>Removes everything under a deleted or moved folder.</summary>
		public void RemoveTree(string folderPath)
		{
			var prefix = folderPath.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
			for (var i = 0; i < _names.Count; i++)
			{
				if (_deleted[i])
					continue;

				var folder = _folders[_folderOf[i]];
				if (folder.Equals(folderPath, StringComparison.OrdinalIgnoreCase) || folder.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
				{
					_deleted[i] = true;
					_deletedCount++;
				}
			}
		}

		public bool FolderIsEmpty(string folderPath)
		{
			if (!_folderIds.TryGetValue(folderPath, out var folderId))
				return true;

			for (var i = 0; i < _names.Count; i++)
			{
				if (!_deleted[i] && _folderOf[i] == folderId)
					return false;
			}

			return true;
		}

		public bool IsDeleted(int index) => _deleted[index];

		public bool IsDirectory(int index) => _isDirectory[index];

		public string Name(int index) => _names[index];

		public string Folded(int index) => _folded[index];

		public long Ticks(int index) => _ticks[index];

		public string FolderPath(int index) => _folders[_folderOf[index]];

		public IndexedItem ToItem(int index)
			=> new(Path.Combine(FolderPath(index), _names[index]), _names[index], _isDirectory[index], _sizes[index], new DateTime(_ticks[index], DateTimeKind.Utc));

		public IEnumerable<(string Folder, (string Name, bool IsDirectory, long Size, long Ticks) Item)> Enumerate()
		{
			for (var i = 0; i < _names.Count; i++)
			{
				if (!_deleted[i])
					yield return (FolderPath(i), (_names[i], _isDirectory[i], _sizes[i], _ticks[i]));
			}
		}

		/// <summary>Writes live entries only, with folder ids renumbered.</summary>
		public void Write(BinaryWriter writer)
		{
			var used = new Dictionary<int, int>();
			var folders = new List<string>();
			for (var i = 0; i < _names.Count; i++)
			{
				if (!_deleted[i] && !used.ContainsKey(_folderOf[i]))
				{
					used[_folderOf[i]] = folders.Count;
					folders.Add(_folders[_folderOf[i]]);
				}
			}

			WriteStrings(writer, folders);
			writer.Write(_names.Count - _deletedCount);
			for (var i = 0; i < _names.Count; i++)
			{
				if (_deleted[i])
					continue;

				writer.Write(used[_folderOf[i]]);
				writer.Write(_names[i]);
				writer.Write(_sizes[i]);
				writer.Write(_ticks[i]);
				writer.Write(_isDirectory[i]);
			}
		}

		public int LiveCount
			=> _names.Count - _deletedCount;

		private sealed class KeyComparer : IEqualityComparer<(int, string)>
		{
			public bool Equals((int, string) x, (int, string) y)
				=> x.Item1 == y.Item1 && string.Equals(x.Item2, y.Item2, StringComparison.OrdinalIgnoreCase);

			public int GetHashCode((int, string) obj)
				=> HashCode.Combine(obj.Item1, StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Item2));
		}
	}
}
