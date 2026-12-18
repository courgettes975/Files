// Copyright (c) NEXUS
// Licensed under the MIT License.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Nexus.Automation.Rules
{
	/// <summary>
	/// Watches the folders of the enabled rules and applies them to new and changed files.
	/// </summary>
	public sealed class AutomationEngine : IDisposable
	{
		private readonly object _gate = new();
		private readonly Dictionary<string, FileSystemWatcher> _watchers = [];
		private readonly ConcurrentDictionary<string, DateTime> _pending = new(StringComparer.OrdinalIgnoreCase);
		private readonly ConcurrentDictionary<string, DateTime> _produced = new(StringComparer.OrdinalIgnoreCase);
		private readonly SemaphoreSlim _apply = new(1, 1);
		private readonly Func<string, bool>? _recycle;
		private IReadOnlyList<AutomationRule> _rules = [];
		private Timer? _timer;
		private int _processing;
		private bool _disposed;

		/// <param name="recycle">Sends a file to the recycle bin; the Recycle action is skipped without it.</param>
		public AutomationEngine(Func<string, bool>? recycle = null)
		{
			_recycle = recycle;
		}

		/// <summary>How long a file must stay unchanged before it is handled.</summary>
		public TimeSpan SettleTime { get; init; } = TimeSpan.FromSeconds(2);

		/// <summary>Raised on a worker thread after each action.</summary>
		public event EventHandler<AutomationEvent>? Applied;

		public IReadOnlyList<AutomationRule> Rules
			=> _rules;

		/// <summary>Replaces the rules and the folders that are watched.</summary>
		public void SetRules(IEnumerable<AutomationRule> rules)
		{
			lock (_gate)
			{
				if (_disposed)
					return;

				_rules = rules.ToList();
				var wanted = _rules
					.Where(rule => rule.Enabled && Directory.Exists(rule.Folder))
					.GroupBy(rule => Path.TrimEndingDirectorySeparator(Path.GetFullPath(rule.Folder)), StringComparer.OrdinalIgnoreCase)
					.ToDictionary(group => group.Key, group => group.Any(rule => rule.IncludeSubfolders), StringComparer.OrdinalIgnoreCase);

				foreach (var (folder, watcher) in _watchers.ToList())
				{
					if (!wanted.TryGetValue(folder, out var subfolders) || watcher.IncludeSubdirectories != subfolders)
					{
						watcher.Dispose();
						_watchers.Remove(folder);
					}
				}

				foreach (var (folder, subfolders) in wanted)
				{
					if (_watchers.ContainsKey(folder))
						continue;

					try
					{
						var watcher = new FileSystemWatcher(folder)
						{
							IncludeSubdirectories = subfolders,
							NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
							InternalBufferSize = 64 * 1024,
						};
						watcher.Created += (_, e) => Enqueue(e.FullPath);
						watcher.Changed += (_, e) => Enqueue(e.FullPath);
						watcher.Renamed += (_, e) => Enqueue(e.FullPath);
						watcher.EnableRaisingEvents = true;
						_watchers[folder] = watcher;
					}
					catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
					{
						Applied?.Invoke(this, new AutomationEvent(DateTime.UtcNow, folder, RuleAction.Move, folder, null, ex.Message));
					}
				}

				_timer ??= new Timer(_ => _ = ProcessPendingSafelyAsync(), null, TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(500));
			}
		}

		/// <summary>Applies a rule to the files already in its folder.</summary>
		/// <returns>The number of files handled.</returns>
		public async Task<int> RunNowAsync(AutomationRule rule, CancellationToken cancellationToken = default)
		{
			if (!Directory.Exists(rule.Folder))
				return 0;

			var files = new DirectoryInfo(rule.Folder)
				.EnumerateFiles("*", new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = rule.IncludeSubfolders, AttributesToSkip = FileAttributes.ReparsePoint })
				.Select(file => file.FullName)
				.ToList();

			var count = 0;
			await _apply.WaitAsync(cancellationToken);
			try
			{
				foreach (var path in files)
				{
					cancellationToken.ThrowIfCancellationRequested();
					if (Apply(rule, path))
						count++;
				}
			}
			finally
			{
				_apply.Release();
			}

			return count;
		}

		/// <summary>Applies the first enabled rule that matches the file. Used by the watchers and by tests.</summary>
		public async Task<bool> HandleAsync(string path)
		{
			await _apply.WaitAsync();
			try
			{
				foreach (var rule in _rules.Where(rule => rule.Enabled))
				{
					if (Apply(rule, path))
						return true;
				}

				return false;
			}
			finally
			{
				_apply.Release();
			}
		}

		private void Enqueue(string path)
		{
			// Files this engine has just written are not handled again.
			if (_produced.TryGetValue(path, out var when) && DateTime.UtcNow - when < TimeSpan.FromSeconds(30))
				return;

			_pending[path] = DateTime.UtcNow;
		}

		private async Task ProcessPendingSafelyAsync()
		{
			// One pass at a time, and a failure must never escape the timer: the task is not awaited
			if (Interlocked.Exchange(ref _processing, 1) == 1)
				return;

			try
			{
				await ProcessPendingAsync();
			}
			catch (Exception ex)
			{
				try
				{
					Applied?.Invoke(this, new AutomationEvent(DateTime.UtcNow, string.Empty, RuleAction.Move, string.Empty, null, ex.Message));
				}
				catch (Exception)
				{
				}
			}
			finally
			{
				Volatile.Write(ref _processing, 0);
			}
		}

		private async Task ProcessPendingAsync()
		{
			var now = DateTime.UtcNow;
			foreach (var (path, changed) in _pending.ToArray())
			{
				if (now - changed < SettleTime)
					continue;

				_pending.TryRemove(path, out _);
				if (!File.Exists(path) || IsLocked(path))
				{
					// Still being written: try again later.
					if (File.Exists(path))
						_pending.TryAdd(path, now);

					continue;
				}

				await HandleAsync(path);
			}

			foreach (var (path, when) in _produced.ToArray())
			{
				if (now - when > TimeSpan.FromMinutes(1))
					_produced.TryRemove(path, out _);
			}
		}

		private bool Apply(AutomationRule rule, string path)
		{
			var file = new FileInfo(path);
			var now = DateTime.UtcNow;
			string? target = null;
			try
			{
				// An invalid or too slow regular expression in a rule fails this file, not the engine
				if (!RuleMatcher.Matches(rule, file, now))
					return false;

				if (rule.Action == RuleAction.Recycle)
				{
					if (_recycle is null || !_recycle(file.FullName))
						throw new IOException("Recycle bin not available");
				}
				else
				{
					var planned = RuleMatcher.PlannedTarget(rule, file, now)!;
					if (string.Equals(planned, file.FullName, StringComparison.OrdinalIgnoreCase))
						return false;

					Directory.CreateDirectory(Path.GetDirectoryName(planned)!);
					target = RuleMatcher.UniquePath(planned);
					_produced[target] = DateTime.UtcNow;
					if (rule.Action == RuleAction.Copy)
						File.Copy(file.FullName, target, false);
					else
						File.Move(file.FullName, target, false);
				}

				Applied?.Invoke(this, new AutomationEvent(DateTime.UtcNow, rule.Name, rule.Action, file.FullName, target, null));
				return true;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or RegexMatchTimeoutException)
			{
				Applied?.Invoke(this, new AutomationEvent(DateTime.UtcNow, rule.Name, rule.Action, file.FullName, target, ex.Message));
				return false;
			}
		}

		private static bool IsLocked(string path)
		{
			try
			{
				using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
				return false;
			}
			catch (IOException)
			{
				return true;
			}
			catch (UnauthorizedAccessException)
			{
				return false;
			}
		}

		public void Dispose()
		{
			lock (_gate)
			{
				_disposed = true;
				_timer?.Dispose();
				foreach (var watcher in _watchers.Values)
					watcher.Dispose();

				_watchers.Clear();
			}
		}
	}
}
