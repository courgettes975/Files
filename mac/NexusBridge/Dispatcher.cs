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
		_ => throw new NotSupportedException($"Unknown method: {method}"),
	};

	public static Task<JsonNode?> StartAsync(string method, JsonObject args, Job job) => method switch
	{
		"hash" => Hashing.ComputeAsync(args, job),
		"index.rebuild" => SearchService.RebuildAsync(args, job),
		"index.content" => SearchService.ContentAsync(args, job),
		"space.scan" => ToolsService.SpaceScanAsync(args, job),
		"duplicates" => ToolsService.DuplicatesAsync(args, job),
		_ => throw new NotSupportedException($"Unknown job: {method}"),
	};
}
