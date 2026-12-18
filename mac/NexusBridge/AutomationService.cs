using System.Text.Json.Nodes;
using Nexus.Automation.Rules;

namespace Nexus.Mac.Bridge;

/// <summary>Watched folder rules (Nexus.Automation).</summary>
static class AutomationService
{
	static readonly RuleStore _store = new(Path.Combine(Json.DataFolder, "Automation"));
	static readonly Lazy<AutomationEngine> _engine = new(() =>
	{
		var engine = new AutomationEngine(MoveToTrash);
		engine.Applied += (_, e) => Events.Emit("automation", Event(e));
		engine.SetRules(_store.Load());
		return engine;
	});

	/// <summary>Moves a file into the user's Trash, with a free name.</summary>
	static bool MoveToTrash(string path)
	{
		try
		{
			var trash = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".Trash");
			var target = RuleMatcher.UniquePath(Path.Combine(trash, Path.GetFileName(path)));
			File.Move(path, target);
			return true;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return false;
		}
	}

	static JsonObject Event(AutomationEvent e) => new()
	{
		["time"] = Json.Iso(e.TimeUtc),
		["rule"] = e.RuleName,
		["action"] = e.Action.ToString(),
		["source"] = e.Source,
		["target"] = e.Target,
		["error"] = e.Error,
	};

	static JsonObject Rule(AutomationRule r) => new()
	{
		["id"] = r.Id,
		["name"] = r.Name,
		["enabled"] = r.Enabled,
		["folder"] = r.Folder,
		["subfolders"] = r.IncludeSubfolders,
		["patterns"] = r.Patterns,
		["minSize"] = r.MinSize,
		["olderThanDays"] = r.OlderThanDays,
		["action"] = r.Action.ToString(),
		["destination"] = r.Destination,
		["renamePattern"] = r.RenamePattern,
		["dateFormat"] = r.DateFolderFormat,
	};

	static AutomationRule Parse(JsonObject a) => new()
	{
		Id = a.Str("id") is { Length: > 0 } id ? id : Guid.NewGuid().ToString("N"),
		Name = a.Str("name"),
		Enabled = a.Bool("enabled", true),
		Folder = a.Required("folder"),
		IncludeSubfolders = a.Bool("subfolders"),
		Patterns = a.Str("patterns"),
		MinSize = a.Long("minSize"),
		OlderThanDays = a.Int("olderThanDays"),
		Action = Enum.TryParse<RuleAction>(a.Str("action", "Move"), out var action) ? action : RuleAction.Move,
		Destination = a.Str("destination"),
		RenamePattern = a.Str("renamePattern", "{date:yyyy-MM-dd} {name}"),
		DateFolderFormat = a.Str("dateFormat", "yyyy/MM").Replace('\\', '/'),
	};

	/// <summary>Starts watching the enabled rules.</summary>
	public static JsonNode Start() => Rules();

	public static JsonNode Rules() => Json.Array(_engine.Value.Rules, Rule);

	public static JsonNode Save(JsonObject args)
	{
		var rule = Parse(args);
		var rules = _engine.Value.Rules.Where(r => r.Id != rule.Id).Append(rule).ToList();
		_store.Save(rules);
		_engine.Value.SetRules(rules);
		return Rules();
	}

	public static JsonNode Remove(JsonObject args)
	{
		var rules = _engine.Value.Rules.Where(r => r.Id != args.Required("id")).ToList();
		_store.Save(rules);
		_engine.Value.SetRules(rules);
		return Rules();
	}

	public static async Task<JsonNode?> RunNowAsync(JsonObject args, Job job)
	{
		var rule = _engine.Value.Rules.First(r => r.Id == args.Required("id"));
		return await _engine.Value.RunNowAsync(rule, job.Cancellation);
	}
}
