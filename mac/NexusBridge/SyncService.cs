using System.Text.Json.Nodes;
using Nexus.Sync.Compare;
using Nexus.Sync.Sync;
using Nexus.Sync.Versioning;

namespace Nexus.Mac.Bridge;

/// <summary>Folder compare, text diff, sync and versioned backup (Nexus.Sync).</summary>
static class SyncService
{
	static readonly Lazy<SyncJobStore> _syncJobs = new(() => new SyncJobStore(Path.Combine(Json.DataFolder, "sync-jobs.json")));
	static readonly Lazy<BackupJobStore> _backupJobs = new(() => new BackupJobStore(Path.Combine(Json.DataFolder, "backup-jobs.json")));

	static JsonObject? Side(CompareSide? side) => side is null ? null : new JsonObject
	{
		["isFolder"] = side.IsFolder,
		["size"] = side.Size,
		["modified"] = Json.Iso(side.LastWriteUtc),
	};

	public static async Task<JsonNode?> CompareAsync(JsonObject args, Job job)
	{
		var options = new CompareOptions
		{
			CompareContent = args.Bool("content"),
			IncludeSame = args.Bool("includeSame", true),
			ExcludedNames = args.Strings("excluded"),
		};
		var entries = await FolderComparer.CompareAsync(args.Required("left"), args.Required("right"), options, job.Cancellation);
		return Json.Array(entries, entry => new JsonObject
		{
			["path"] = entry.RelativePath,
			["status"] = entry.Status.ToString(),
			["left"] = Side(entry.Left),
			["right"] = Side(entry.Right),
		});
	}

	public static JsonNode Diff(JsonObject args)
	{
		var left = TextDiff.SplitLines(File.ReadAllText(args.Required("left")));
		var right = TextDiff.SplitLines(File.ReadAllText(args.Required("right")));
		var rows = TextDiff.ToSideBySide(TextDiff.Compute(left, right, args.Bool("ignoreWhitespace")));
		return Json.Array(rows, row => new JsonObject
		{
			["ln"] = row.LeftNumber,
			["lt"] = row.LeftText,
			["lk"] = row.LeftKind.ToString(),
			["rn"] = row.RightNumber,
			["rt"] = row.RightText,
			["rk"] = row.RightKind.ToString(),
		});
	}

	static SyncMode Mode(JsonObject args) => Enum.TryParse<SyncMode>(args.Str("mode", "Update"), out var mode) ? mode : SyncMode.Update;

	public static async Task<JsonNode?> PlanAsync(JsonObject args, Job job)
	{
		var actions = await FolderSync.PlanAsync(args.Required("left"), args.Required("right"), Mode(args), args.Bool("content"), job.Cancellation);
		return Json.Array(actions, action => new JsonObject
		{
			["kind"] = action.Kind.ToString(),
			["path"] = action.RelativePath,
			["isFolder"] = action.IsFolder,
			["size"] = action.Size,
		});
	}

	static Progress<SyncProgress> Reporter(Job job) => new(p => job.Progress(new JsonObject { ["done"] = p.Done, ["total"] = p.Total, ["path"] = p.RelativePath }));

	static JsonObject Result(SyncResult result) => new()
	{
		["copied"] = result.Copied,
		["deleted"] = result.Deleted,
		["conflicts"] = Json.Array(result.Conflicts, c => c),
		["failures"] = Json.Array(result.Failures, f => $"{f.Path} : {f.Error}"),
		["summary"] = Summary(result),
	};

	static string Summary(SyncResult result)
		=> $"{result.Copied} copie(s), {result.Deleted} suppression(s), {result.Conflicts.Count} conflit(s), {result.Failures.Count} erreur(s)";

	public static async Task<JsonNode?> SyncAsync(JsonObject args, Job job)
	{
		var result = await FolderSync.SyncAsync(args.Required("left"), args.Required("right"), Mode(args), args.Bool("content"), Reporter(job), job.Cancellation);
		return Result(result);
	}

	// Sync jobs

	public static JsonNode SyncJobs() => Json.Array(_syncJobs.Value.Jobs, job => new JsonObject
	{
		["id"] = job.Id.ToString(),
		["name"] = job.Name,
		["left"] = job.Left,
		["right"] = job.Right,
		["mode"] = job.Mode.ToString(),
		["content"] = job.CompareContent,
		["interval"] = job.IntervalMinutes,
		["lastRun"] = job.LastRunUtc is { } d ? Json.Iso(d) : null,
		["lastResult"] = job.LastResult,
		["due"] = job.IsDue(DateTime.UtcNow),
	});

	public static JsonNode? SaveSyncJob(JsonObject args)
	{
		var id = Guid.TryParse(args.Str("id"), out var g) ? g : Guid.NewGuid();
		var old = _syncJobs.Value.Jobs.FirstOrDefault(j => j.Id == id);
		_syncJobs.Value.Save(new SyncJob
		{
			Id = id,
			Name = args.Str("name"),
			Left = args.Required("left"),
			Right = args.Required("right"),
			Mode = Mode(args),
			CompareContent = args.Bool("content"),
			IntervalMinutes = args.Int("interval"),
			LastRunUtc = old?.LastRunUtc,
			LastResult = old?.LastResult ?? string.Empty,
		});
		return id.ToString();
	}

	public static JsonNode? RemoveSyncJob(JsonObject args)
	{
		_syncJobs.Value.Remove(Guid.Parse(args.Required("id")));
		return null;
	}

	public static async Task<JsonNode?> RunSyncJobAsync(JsonObject args, Job job)
	{
		var stored = _syncJobs.Value.Jobs.First(j => j.Id == Guid.Parse(args.Required("id")));
		string summary;
		JsonObject answer;
		try
		{
			var result = await FolderSync.SyncAsync(stored.Left, stored.Right, stored.Mode, stored.CompareContent, Reporter(job), job.Cancellation);
			answer = Result(result);
			summary = Summary(result);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			summary = "Erreur : " + ex.Message;
			answer = new JsonObject { ["summary"] = summary };
		}
		_syncJobs.Value.Save(stored with { LastRunUtc = DateTime.UtcNow, LastResult = summary });
		return answer;
	}

	// Backups

	public static async Task<JsonNode?> BackupAsync(JsonObject args, Job job)
	{
		var result = await VersionedBackup.RunAsync(args.Required("source"), args.Required("destination"), args.Int("keep", 30), Reporter(job), job.Cancellation);
		return BackupResult(result);
	}

	static JsonObject BackupResult(BackupResult result) => new()
	{
		["version"] = result.VersionId,
		["changed"] = result.Changed,
		["unchanged"] = result.Unchanged,
		["pruned"] = result.Pruned,
		["failures"] = Json.Array(result.Failures, f => $"{f.Path} : {f.Error}"),
		["summary"] = BackupSummary(result),
	};

	static string BackupSummary(BackupResult result)
		=> $"{result.Changed} modifie(s), {result.Unchanged} inchange(s), {result.Pruned} version(s) fusionnee(s), {result.Failures.Count} erreur(s)";

	public static JsonNode Versions(JsonObject args) => Json.Array(VersionedBackup.GetVersions(args.Required("destination")), v => new JsonObject
	{
		["id"] = v.Id,
		["created"] = Json.Iso(v.CreatedUtc),
		["files"] = v.FileCount,
		["size"] = v.TotalSize,
		["changed"] = v.ChangedCount,
	});

	public static JsonNode FileVersions(JsonObject args)
	{
		var destination = args.Required("destination");
		var relative = args.Required("path");
		return Json.Array(VersionedBackup.GetFileVersions(destination, relative), v => new JsonObject
		{
			["version"] = v.VersionId,
			["created"] = Json.Iso(v.CreatedUtc),
			["size"] = v.Size,
			["modified"] = Json.Iso(v.LastWriteUtc),
			["stored"] = VersionedBackup.GetStoredPath(destination, v, relative),
		});
	}

	public static async Task<JsonNode?> RestoreAsync(JsonObject args, Job job)
	{
		var relative = args.Str("path");
		var count = await VersionedBackup.RestoreAsync(args.Required("destination"), args.Required("version"), args.Required("target"), relative.Length > 0 ? relative : null, Reporter(job), job.Cancellation);
		return count;
	}

	public static JsonNode BackupJobs() => Json.Array(_backupJobs.Value.Jobs, job => new JsonObject
	{
		["id"] = job.Id.ToString(),
		["name"] = job.Name,
		["source"] = job.Source,
		["destination"] = job.Destination,
		["keep"] = job.KeepVersions,
		["interval"] = job.IntervalMinutes,
		["lastRun"] = job.LastRunUtc is { } d ? Json.Iso(d) : null,
		["lastResult"] = job.LastResult,
		["due"] = job.IsDue(DateTime.UtcNow),
	});

	public static JsonNode? SaveBackupJob(JsonObject args)
	{
		var id = Guid.TryParse(args.Str("id"), out var g) ? g : Guid.NewGuid();
		var old = _backupJobs.Value.Jobs.FirstOrDefault(j => j.Id == id);
		_backupJobs.Value.Save(new BackupJob
		{
			Id = id,
			Name = args.Str("name"),
			Source = args.Required("source"),
			Destination = args.Required("destination"),
			KeepVersions = Math.Max(1, args.Int("keep", 30)),
			IntervalMinutes = args.Int("interval"),
			LastRunUtc = old?.LastRunUtc,
			LastResult = old?.LastResult ?? string.Empty,
		});
		return id.ToString();
	}

	public static JsonNode? RemoveBackupJob(JsonObject args)
	{
		_backupJobs.Value.Remove(Guid.Parse(args.Required("id")));
		return null;
	}

	public static async Task<JsonNode?> RunBackupJobAsync(JsonObject args, Job job)
	{
		var stored = _backupJobs.Value.Jobs.First(j => j.Id == Guid.Parse(args.Required("id")));
		string summary;
		JsonObject answer;
		try
		{
			var result = await VersionedBackup.RunAsync(stored.Source, stored.Destination, stored.KeepVersions, Reporter(job), job.Cancellation);
			answer = BackupResult(result);
			summary = BackupSummary(result);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			summary = "Erreur : " + ex.Message;
			answer = new JsonObject { ["summary"] = summary };
		}
		_backupJobs.Value.Save(stored with { LastRunUtc = DateTime.UtcNow, LastResult = summary });
		return answer;
	}
}
