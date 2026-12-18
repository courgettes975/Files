using System.Text.Json.Nodes;
using Nexus.Operations.Rename;
using Nexus.Operations.Space;

namespace Nexus.Mac.Bridge;

/// <summary>Bulk rename, disk space and duplicate files (Nexus.Operations).</summary>
static class ToolsService
{
	static RenameOptions Options(JsonObject args) => new()
	{
		Pattern = args.Str("pattern", "{name}"),
		Find = args.Str("find"),
		Replace = args.Str("replace"),
		UseRegex = args.Bool("regex"),
		MatchCase = args.Bool("matchCase"),
		Case = Enum.TryParse<RenameCase>(args.Str("case", "Keep"), out var c) ? c : RenameCase.Keep,
		LowerCaseExtension = args.Bool("lowerExtension"),
		CounterStart = args.Int("counterStart", 1),
		CounterStep = args.Int("counterStep", 1),
	};

	public static JsonNode RenamePlan(JsonObject args)
	{
		var plan = RenamePlanner.Plan(args.Strings("paths"), Options(args), ExifDate.Read);
		return Json.Array(plan, item => new JsonObject
		{
			["oldPath"] = item.OldPath,
			["newName"] = item.NewName,
			["status"] = item.Status.ToString(),
			["error"] = item.Error,
		});
	}

	public static JsonNode RenameApply(JsonObject args)
	{
		var plan = RenamePlanner.Plan(args.Strings("paths"), Options(args), ExifDate.Read);
		var steps = RenameExecutor.Apply(plan);
		return Steps(steps);
	}

	public static JsonNode RenameUndo(JsonObject args)
	{
		var steps = new List<RenameStep>();
		if (args["steps"] is JsonArray array)
			foreach (var node in array.OfType<JsonObject>())
				steps.Add(new RenameStep(node.Str("from"), node.Str("to")));
		return Steps(RenameExecutor.Undo(steps));
	}

	static JsonArray Steps(IReadOnlyList<RenameStep> steps)
		=> Json.Array(steps, step => new JsonObject { ["from"] = step.From, ["to"] = step.To });

	static readonly Dictionary<string, SpaceNode> _scans = [];

	public static async Task<JsonNode?> SpaceScanAsync(JsonObject args, Job job)
	{
		var root = args.Required("root");
		var last = DateTime.MinValue;
		var progress = new Progress<ScanProgress>(p =>
		{
			if ((DateTime.UtcNow - last).TotalMilliseconds < 300)
				return;
			last = DateTime.UtcNow;
			job.Progress(new JsonObject { ["files"] = p.Files, ["bytes"] = p.Bytes, ["folder"] = p.CurrentFolder });
		});
		var node = await SpaceScanner.ScanAsync(root, progress, keepFiles: true, job.Cancellation);
		var id = Guid.NewGuid().ToString("N");
		lock (_scans)
		{
			_scans.Clear();
			_scans[id] = node;
		}
		return new JsonObject { ["scan"] = id, ["root"] = Node(node, 1) };
	}

	static SpaceNode Find(JsonObject args)
	{
		SpaceNode? root;
		lock (_scans)
			_scans.TryGetValue(args.Required("scan"), out root);
		if (root is null)
			throw new InvalidOperationException("Scan expired");
		var path = args.Str("path", root.Path);
		var node = root;
		while (!string.Equals(node.Path, path, StringComparison.Ordinal))
		{
			var next = node.Children.FirstOrDefault(child => child.IsFolder && (path == child.Path || path.StartsWith(child.Path.TrimEnd('/') + "/", StringComparison.Ordinal)));
			if (next is null)
				throw new DirectoryNotFoundException(path);
			node = next;
		}
		return node;
	}

	public static JsonNode SpaceNode(JsonObject args) => Node(Find(args), Math.Clamp(args.Int("depth", 1), 0, 3));

	public static JsonNode SpaceLargest(JsonObject args)
		=> Json.Array(SpaceScanner.LargestFiles(Find(args), args.Int("count", 100)), node => Node(node, 0));

	static JsonObject Node(SpaceNode node, int depth)
	{
		var result = new JsonObject
		{
			["path"] = node.Path,
			["name"] = node.Name,
			["isFolder"] = node.IsFolder,
			["size"] = node.Size,
			["files"] = node.FileCount,
			["errors"] = node.Errors,
		};
		if (depth > 0 && node.IsFolder)
			result["children"] = Json.Array(node.Children.OrderByDescending(child => child.Size).Take(400), child => Node(child, depth - 1));
		return result;
	}

	public static JsonNode Treemap(JsonObject args)
	{
		var sizes = args["sizes"] is JsonArray array ? array.Select(n => n?.GetValue<double>() ?? 0).ToList() : [];
		var rects = Nexus.Operations.Space.Treemap.Layout(sizes, args.Int("width", 100), args.Int("height", 100));
		return Json.Array(rects, r => new JsonObject { ["i"] = r.Index, ["x"] = r.X, ["y"] = r.Y, ["w"] = r.Width, ["h"] = r.Height });
	}

	public static async Task<JsonNode?> DuplicatesAsync(JsonObject args, Job job)
	{
		var last = DateTime.MinValue;
		var progress = new Progress<DuplicateProgress>(p =>
		{
			if ((DateTime.UtcNow - last).TotalMilliseconds < 300)
				return;
			last = DateTime.UtcNow;
			job.Progress(new JsonObject { ["step"] = p.Step, ["done"] = p.Done, ["total"] = p.Total });
		});
		var groups = await DuplicateFinder.FindAsync(args.Strings("roots"), Math.Max(1, args.Long("minSize", 1)), progress, job.Cancellation);
		return Json.Array(groups.OrderByDescending(g => g.Wasted), group => new JsonObject
		{
			["size"] = group.Size,
			["hash"] = group.Hash,
			["wasted"] = group.Wasted,
			["files"] = Json.Array(group.Files, file => new JsonObject { ["path"] = file.Path, ["modified"] = Json.Iso(file.LastWriteUtc) }),
		});
	}
}
