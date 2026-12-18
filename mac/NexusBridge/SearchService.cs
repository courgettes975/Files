using System.Text.Json.Nodes;
using Nexus.Search.Index;
using Nexus.Search.Notes;

namespace Nexus.Mac.Bridge;

/// <summary>Instant search (Nexus.Search file index), search in file content and notes.</summary>
static class SearchService
{
	static readonly Lazy<FileIndex> _index = new(() =>
	{
		var index = new FileIndex(Path.Combine(Json.DataFolder, "index.nxi"));
		index.Load();
		return index;
	});

	static readonly Lazy<NoteIndex> _notes = new(() => new NoteIndex(Path.Combine(Json.DataFolder, "notes.json")));

	static JsonObject Item(IndexedItem item) => new()
	{
		["path"] = item.Path,
		["name"] = item.Name,
		["isDirectory"] = item.IsDirectory,
		["size"] = item.Size,
		["modified"] = Json.Iso(item.ModifiedUtc),
	};

	public static JsonNode Status()
	{
		var index = _index.Value;
		return new JsonObject
		{
			["count"] = index.Count,
			["roots"] = Json.Array(index.Roots, root => root),
			["building"] = index.IsBuilding,
			["stale"] = index.IsStale,
			["lastBuilt"] = index.LastBuiltUtc is { } date ? Json.Iso(date) : null,
		};
	}

	public static async Task<JsonNode?> RebuildAsync(JsonObject args, Job job)
	{
		var roots = args.Strings("roots");
		if (roots.Count == 0)
			roots = [Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)];
		var index = _index.Value;
		using var timer = new Timer(_ => job.Progress(new JsonObject { ["count"] = index.Count }), null, 500, 500);
		await index.RebuildAsync(roots, job.Cancellation);
		index.Save();
		return Status();
	}

	public static JsonNode Search(JsonObject args)
	{
		var query = SearchQuery.Parse(args.Str("query"));
		var results = _index.Value.Search(query, args.Int("max", 300));
		return Json.Array(results, Item);
	}

	public static async Task<JsonNode?> ContentAsync(JsonObject args, Job job)
	{
		var query = SearchQuery.Parse(args.Str("query"));
		var phrase = args.Str("phrase", query.Phrase);
		var candidates = _index.Value.FilesMatchingFilters(SearchQuery.Parse(args.Str("filters")));
		var folder = args.Str("folder");
		if (folder.Length > 0)
		{
			var prefix = folder.TrimEnd('/') + "/";
			candidates = candidates.Where(item => item.Path.StartsWith(prefix, StringComparison.Ordinal)).ToList();
		}
		var count = 0;
		await foreach (var match in ContentSearch.SearchAsync(candidates, phrase, args.Int("max", 300), job.Cancellation))
		{
			count++;
			var item = Item(match.Item);
			item["line"] = match.LineNumber;
			item["excerpt"] = match.Excerpt;
			job.Progress(item);
		}
		return new JsonObject { ["count"] = count };
	}

	public static JsonNode NoteGet(JsonObject args) => _notes.Value.Get(args.Required("path"));

	public static JsonNode? NoteSet(JsonObject args)
	{
		_notes.Value.Set(args.Required("path"), args.Str("text"));
		return null;
	}

	public static JsonNode? NoteMove(JsonObject args)
	{
		_notes.Value.Move(args.Required("from"), args.Required("to"));
		return null;
	}

	public static JsonNode Notes(JsonObject args)
	{
		var notes = _notes.Value;
		notes.Prune(path => File.Exists(path) || Directory.Exists(path));
		var tagged = new List<(string Path, IReadOnlyList<string> TagIds)>();
		if (args["tagged"] is JsonArray array)
		{
			foreach (var node in array.OfType<JsonObject>())
				tagged.Add((node.Str("path"), node.Strings("tags")));
		}
		var folder = args.Str("folder");
		var items = NoteIndex.Filter(tagged, notes.Notes, args.Strings("tags"), args.Str("text"), folder.Length > 0 ? folder : null);
		return Json.Array(items, item => new JsonObject
		{
			["path"] = item.Path,
			["tags"] = Json.Array(item.TagIds, tag => tag),
			["note"] = item.Note,
		});
	}
}
