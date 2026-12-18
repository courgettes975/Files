using System.Text.Json.Nodes;

namespace Nexus.Mac.Bridge;

/// <summary>Small helpers to read arguments and build answers.</summary>
static class Json
{
	public static string Str(this JsonObject args, string key, string fallback = "")
		=> args[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : fallback;

	public static string Required(this JsonObject args, string key)
		=> args[key] is JsonValue value && value.TryGetValue<string>(out var text) && text.Length > 0 ? text : throw new ArgumentException($"Missing {key}");

	public static int Int(this JsonObject args, string key, int fallback = 0)
		=> args[key] is JsonValue value && value.TryGetValue<double>(out var number) ? (int)number : fallback;

	public static long Long(this JsonObject args, string key, long fallback = 0)
		=> args[key] is JsonValue value && value.TryGetValue<double>(out var number) ? (long)number : fallback;

	public static bool Bool(this JsonObject args, string key, bool fallback = false)
		=> args[key] is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : fallback;

	public static List<string> Strings(this JsonObject args, string key)
		=> args[key] is JsonArray array ? array.Select(node => node?.GetValue<string>() ?? string.Empty).Where(s => s.Length > 0).ToList() : [];

	public static JsonArray Array<T>(IEnumerable<T> items, Func<T, JsonNode?> map)
	{
		var array = new JsonArray();
		foreach (var item in items)
			array.Add(map(item));
		return array;
	}

	public static string Iso(DateTime date) => date.ToUniversalTime().ToString("O");

	/// <summary>Folder for NEXUS data on the Mac.</summary>
	public static string DataFolder
	{
		get
		{
			var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "NEXUS");
			Directory.CreateDirectory(folder);
			return folder;
		}
	}
}
