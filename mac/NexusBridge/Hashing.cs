using System.Text.Json.Nodes;
using Files.Shared.Helpers;

namespace Nexus.Mac.Bridge;

/// <summary>File checksums, computed with Nexus.Core.</summary>
static class Hashing
{
	public static async Task<JsonNode?> ComputeAsync(JsonObject args, Job job)
	{
		var path = (string?)args["path"] ?? throw new ArgumentException("path");
		var result = new JsonObject();
		foreach (var algorithm in new[] { "CRC32", "MD5", "SHA1", "SHA256" })
		{
			job.Cancellation.ThrowIfCancellationRequested();
			await using var stream = File.OpenRead(path);
			result[algorithm] = algorithm switch
			{
				"CRC32" => await ChecksumHelpers.CreateCRC32(stream, job.Cancellation),
				"MD5" => await ChecksumHelpers.CreateMD5(stream, job.Cancellation),
				"SHA1" => await ChecksumHelpers.CreateSHA1(stream, job.Cancellation),
				_ => await ChecksumHelpers.CreateSHA256(stream, job.Cancellation),
			};
			job.Progress(new JsonObject { ["algorithm"] = algorithm, ["value"] = result[algorithm]!.DeepClone() });
		}
		return result;
	}
}
