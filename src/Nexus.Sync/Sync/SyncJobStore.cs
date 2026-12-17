// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nexus.Sync.Sync;

/// <summary>A saved synchronisation between two folders.</summary>
public sealed record SyncJob
{
	public Guid Id { get; init; } = Guid.NewGuid();

	public string Name { get; init; } = string.Empty;

	public string Left { get; init; } = string.Empty;

	public string Right { get; init; } = string.Empty;

	public SyncMode Mode { get; init; } = SyncMode.Update;

	public bool CompareContent { get; init; }

	/// <summary>Minutes between automatic runs; 0 runs only on demand.</summary>
	public int IntervalMinutes { get; init; }

	public DateTime? LastRunUtc { get; init; }

	/// <summary>Short text of the last run, shown in the list.</summary>
	public string LastResult { get; init; } = string.Empty;

	public bool IsDue(DateTime nowUtc)
		=> IntervalMinutes > 0 && (LastRunUtc is not { } last || nowUtc - last >= TimeSpan.FromMinutes(IntervalMinutes));
}

/// <summary>
/// Saves the synchronisation jobs in one JSON file.
/// </summary>
public sealed class SyncJobStore
{
	private readonly Lock _lock = new();
	private readonly string _path;
	private List<SyncJob> _jobs;

	public SyncJobStore(string path)
	{
		_path = path;
		_jobs = Load(path);
	}

	public event EventHandler? Changed;

	public IReadOnlyList<SyncJob> Jobs
	{
		get
		{
			lock (_lock)
				return _jobs.ToList();
		}
	}

	/// <summary>Adds or replaces a job, by id.</summary>
	public void Save(SyncJob job)
		=> Update(jobs =>
		{
			var index = jobs.FindIndex(x => x.Id == job.Id);
			var list = jobs.ToList();
			if (index < 0)
				list.Add(job);
			else
				list[index] = job;
			return list;
		});

	public void Remove(Guid id)
		=> Update(jobs => jobs.Where(x => x.Id != id).ToList());

	private void Update(Func<List<SyncJob>, List<SyncJob>> change)
	{
		lock (_lock)
		{
			_jobs = change(_jobs);
			Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
			var temporary = _path + ".tmp";
			File.WriteAllText(temporary, JsonSerializer.Serialize(_jobs, SyncJsonContext.Default.ListSyncJob));
			File.Move(temporary, _path, true);
		}

		Changed?.Invoke(this, EventArgs.Empty);
	}

	private static List<SyncJob> Load(string path)
	{
		try
		{
			return File.Exists(path) ? JsonSerializer.Deserialize(File.ReadAllText(path), SyncJsonContext.Default.ListSyncJob) ?? [] : [];
		}
		catch (JsonException)
		{
			return [];
		}
	}
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(List<SyncJob>))]
internal sealed partial class SyncJsonContext : JsonSerializerContext
{
}
