// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Text;
using System.Text.Json;

namespace Nexus.Operations.History
{
	/// <summary>
	/// Persistent journal of the file operations done in NEXUS, one JSON line per entry.
	/// </summary>
	public sealed class OperationJournal
	{
		private readonly object _gate = new();
		private readonly string _path;
		private readonly List<JournalEntry> _entries = [];

		public OperationJournal(string path, int maxEntries = 2000, TimeSpan? maxAge = null)
		{
			_path = path;
			MaxEntries = maxEntries;
			MaxAge = maxAge ?? TimeSpan.FromDays(180);
		}

		public int MaxEntries { get; }

		public TimeSpan MaxAge { get; }

		/// <summary>Raised after an entry is added or changed, outside the lock.</summary>
		public event EventHandler? Changed;

		/// <summary>Entries, newest first.</summary>
		public IReadOnlyList<JournalEntry> Entries
		{
			get
			{
				lock (_gate)
					return Enumerable.Reverse(_entries).ToList();
			}
		}

		/// <summary>Reads the journal file. Unreadable lines are skipped.</summary>
		public void Load()
		{
			var loaded = new List<JournalEntry>();
			if (File.Exists(_path))
			{
				foreach (var line in File.ReadLines(_path, Encoding.UTF8))
				{
					if (string.IsNullOrWhiteSpace(line))
						continue;

					try
					{
						if (JsonSerializer.Deserialize(line, JournalJsonContext.Default.JournalEntry) is { } entry)
							loaded.Add(entry);
					}
					catch (JsonException)
					{
					}
				}
			}

			// A later line for the same id (an undo mark) replaces the earlier one.
			var latest = new Dictionary<Guid, JournalEntry>();
			var order = new List<Guid>();
			foreach (var entry in loaded)
			{
				if (!latest.ContainsKey(entry.Id))
					order.Add(entry.Id);

				latest[entry.Id] = entry;
			}

			lock (_gate)
			{
				// Keep what was added while the file was being read.
				var added = _entries.Where(entry => !latest.ContainsKey(entry.Id)).ToList();
				_entries.Clear();
				_entries.AddRange(order.Select(id => latest[id]).Concat(added).OrderBy(entry => entry.TimeUtc));
				var pruned = Prune();
				if (pruned || loaded.Count != _entries.Count)
					Rewrite();
			}
		}

		public void Add(JournalEntry entry)
		{
			lock (_gate)
			{
				_entries.Add(entry);
				if (Prune())
					Rewrite();
				else
					AppendLine(entry);
			}

			Changed?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>Records that an entry was undone, or done again.</summary>
		public JournalEntry? MarkUndone(Guid id, bool undone = true)
		{
			JournalEntry? updated;
			lock (_gate)
			{
				var index = _entries.FindIndex(entry => entry.Id == id);
				if (index < 0)
					return null;

				updated = _entries[index] with { UndoneUtc = undone ? DateTime.UtcNow : null };
				_entries[index] = updated;
				AppendLine(updated);
			}

			Changed?.Invoke(this, EventArgs.Empty);
			return updated;
		}

		public void Clear()
		{
			lock (_gate)
			{
				_entries.Clear();
				Rewrite();
			}

			Changed?.Invoke(this, EventArgs.Empty);
		}

		private bool Prune()
		{
			var limit = DateTime.UtcNow - MaxAge;
			var removed = _entries.RemoveAll(entry => entry.TimeUtc < limit);
			if (_entries.Count > MaxEntries)
			{
				removed += _entries.Count - MaxEntries;
				_entries.RemoveRange(0, _entries.Count - MaxEntries);
			}

			return removed > 0;
		}

		private void AppendLine(JournalEntry entry)
		{
			EnsureFolder();
			File.AppendAllText(_path, JsonSerializer.Serialize(entry, JournalJsonContext.Default.JournalEntry) + "\n", Encoding.UTF8);
		}

		private void Rewrite()
		{
			EnsureFolder();
			var temp = _path + ".tmp";
			File.WriteAllLines(temp, _entries.Select(entry => JsonSerializer.Serialize(entry, JournalJsonContext.Default.JournalEntry)), Encoding.UTF8);
			File.Move(temp, _path, true);
		}

		private void EnsureFolder()
		{
			if (Path.GetDirectoryName(_path) is { Length: > 0 } folder)
				Directory.CreateDirectory(folder);
		}
	}
}
