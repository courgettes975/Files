// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Nexus.Sync.Sync;

/// <summary>A saved synchronisation between two folders.</summary>
public sealed record SyncJob : IStoredJob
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

/// <summary>An item saved by <see cref="JobStore{T}"/>.</summary>
public interface IStoredJob
{
	Guid Id { get; }
}

/// <summary>
/// Saves a list of jobs in one JSON file.
/// </summary>
public class JobStore<T> where T : class, IStoredJob
{
	private readonly Lock _lock = new();
	private readonly string _path;
	private readonly JsonTypeInfo<List<T>> _typeInfo;
	private List<T> _jobs;

	public JobStore(string path, JsonTypeInfo<List<T>> typeInfo)
	{
		_path = path;
		_typeInfo = typeInfo;
		_jobs = Load();
	}

	public event EventHandler? Changed;

	public IReadOnlyList<T> Jobs
	{
		get
		{
			lock (_lock)
				return _jobs.ToList();
		}
	}

	/// <summary>Adds or replaces a job, by id.</summary>
	public void Save(T job)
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

	private void Update(Func<List<T>, List<T>> change)
	{
		lock (_lock)
		{
			_jobs = change(_jobs);
			Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
			var temporary = _path + ".tmp";
			File.WriteAllText(temporary, JsonSerializer.Serialize(_jobs, _typeInfo));
			File.Move(temporary, _path, true);
		}

		Changed?.Invoke(this, EventArgs.Empty);
	}

	private List<T> Load()
	{
		try
		{
			return File.Exists(_path) ? JsonSerializer.Deserialize(File.ReadAllText(_path), _typeInfo) ?? [] : [];
		}
		catch (JsonException)
		{
			return [];
		}
	}
}

/// <summary>Saves the synchronisation jobs.</summary>
public sealed class SyncJobStore(string path) : JobStore<SyncJob>(path, SyncJsonContext.Default.ListSyncJob)
{
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(List<SyncJob>))]
[JsonSerializable(typeof(List<Versioning.BackupJob>))]
[JsonSerializable(typeof(Versioning.BackupManifest))]
internal sealed partial class SyncJsonContext : JsonSerializerContext
{
}
