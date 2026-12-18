using System.Text.Json.Nodes;

namespace Nexus.Mac.Bridge;

/// <summary>Routes a method name to the module that handles it.</summary>
static class Dispatcher
{
	public static JsonNode? Call(string method, JsonObject args) => method switch
	{
		"version" => new JsonObject { ["bridge"] = "2", ["runtime"] = Environment.Version.ToString() },
		"index.status" => SearchService.Status(),
		"index.search" => SearchService.Search(args),
		"notes.get" => SearchService.NoteGet(args),
		"notes.set" => SearchService.NoteSet(args),
		"notes.move" => SearchService.NoteMove(args),
		"notes.list" => SearchService.Notes(args),
		"rename.plan" => ToolsService.RenamePlan(args),
		"rename.apply" => ToolsService.RenameApply(args),
		"rename.undo" => ToolsService.RenameUndo(args),
		"space.node" => ToolsService.SpaceNode(args),
		"space.largest" => ToolsService.SpaceLargest(args),
		"treemap" => ToolsService.Treemap(args),
		"diff" => SyncService.Diff(args),
		"sync.jobs" => SyncService.SyncJobs(),
		"sync.saveJob" => SyncService.SaveSyncJob(args),
		"sync.removeJob" => SyncService.RemoveSyncJob(args),
		"backup.versions" => SyncService.Versions(args),
		"backup.fileVersions" => SyncService.FileVersions(args),
		"backup.jobs" => SyncService.BackupJobs(),
		"backup.saveJob" => SyncService.SaveBackupJob(args),
		"backup.removeJob" => SyncService.RemoveBackupJob(args),
		"vault.isVault" => SecurityService.IsVault(args),
		"vault.close" => SecurityService.Close(args),
		"vault.list" => SecurityService.List(args),
		"vault.remove" => SecurityService.Remove(args),
		"vault.rename" => SecurityService.Rename(args),
		_ => throw new NotSupportedException($"Unknown method: {method}"),
	};

	public static Task<JsonNode?> StartAsync(string method, JsonObject args, Job job) => method switch
	{
		"hash" => Hashing.ComputeAsync(args, job),
		"index.rebuild" => SearchService.RebuildAsync(args, job),
		"index.content" => SearchService.ContentAsync(args, job),
		"space.scan" => ToolsService.SpaceScanAsync(args, job),
		"duplicates" => ToolsService.DuplicatesAsync(args, job),
		"compare" => SyncService.CompareAsync(args, job),
		"sync.plan" => SyncService.PlanAsync(args, job),
		"sync.run" => SyncService.SyncAsync(args, job),
		"sync.runJob" => SyncService.RunSyncJobAsync(args, job),
		"backup.run" => SyncService.BackupAsync(args, job),
		"backup.runJob" => SyncService.RunBackupJobAsync(args, job),
		"backup.restore" => SyncService.RestoreAsync(args, job),
		"vault.create" => SecurityService.CreateAsync(args, job),
		"vault.open" => SecurityService.OpenAsync(args, job),
		"vault.add" => SecurityService.AddAsync(args, job),
		"vault.extract" => SecurityService.ExtractAsync(args, job),
		"vault.changePassword" => SecurityService.ChangePasswordAsync(args, job),
		"shred" => SecurityService.ShredAsync(args, job),
		_ => throw new NotSupportedException($"Unknown job: {method}"),
	};
}
