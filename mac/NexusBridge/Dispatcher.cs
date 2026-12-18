using System.Text.Json.Nodes;

namespace Nexus.Mac.Bridge;

/// <summary>Routes a method name to the module that handles it.</summary>
static class Dispatcher
{
	public static JsonNode? Call(string method, JsonObject args) => method switch
	{
		"version" => new JsonObject { ["bridge"] = "1", ["runtime"] = Environment.Version.ToString() },
		_ => throw new NotSupportedException($"Unknown method: {method}"),
	};

	public static Task<JsonNode?> StartAsync(string method, JsonObject args, Job job) => method switch
	{
		"hash" => Hashing.ComputeAsync(args, job),
		_ => throw new NotSupportedException($"Unknown job: {method}"),
	};
}
