using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Nexus.Cloud.Remote;

namespace Nexus.Mac.Bridge;

/// <summary>FTP, FTPS, SFTP and WebDAV connections (Nexus.Cloud.Remote). Passwords stay in the macOS keychain.</summary>
static class RemoteService
{
	static readonly Lazy<RemoteConnectionStore> _store = new(() => new RemoteConnectionStore(Path.Combine(Json.DataFolder, "Remote")));
	static readonly ConcurrentDictionary<string, IRemoteFileSystem> _sessions = new();

	static JsonObject Connection(RemoteConnection c) => new()
	{
		["id"] = c.Id,
		["name"] = c.Name,
		["protocol"] = c.Protocol.ToString(),
		["host"] = c.Host,
		["port"] = c.Port,
		["user"] = c.UserName,
		["startPath"] = c.StartPath,
		["title"] = c.Title,
		["summary"] = c.Summary,
		["unencrypted"] = RemoteProtocols.IsUnencrypted(c.Protocol),
	};

	public static JsonNode List() => Json.Array(_store.Value.Connections, Connection);

	public static JsonNode? Save(JsonObject args)
	{
		var id = args.Str("id");
		var old = _store.Value.Connections.FirstOrDefault(c => c.Id == id);
		var connection = new RemoteConnection
		{
			Id = id.Length > 0 ? id : Guid.NewGuid().ToString("N"),
			Name = args.Str("name"),
			Protocol = Enum.TryParse<RemoteProtocol>(args.Str("protocol", "Sftp"), out var p) ? p : RemoteProtocol.Sftp,
			Host = args.Required("host"),
			Port = args.Int("port"),
			UserName = args.Str("user"),
			StartPath = RemotePath.Normalize(args.Str("startPath", "/")),
			TrustedFingerprint = old?.TrustedFingerprint,
		};
		_store.Value.Save(connection);
		return connection.Id;
	}

	public static JsonNode? Remove(JsonObject args)
	{
		_store.Value.Remove(args.Required("id"));
		return null;
	}

	static IRemoteFileSystem Session(JsonObject args)
		=> _sessions.TryGetValue(args.Required("session"), out var fs) ? fs : throw new InvalidOperationException("Connexion fermee");

	public static async Task<JsonNode?> ConnectAsync(JsonObject args, Job job)
	{
		var connection = _store.Value.Connections.First(c => c.Id == args.Required("id"));
		var password = args.Str("password");
		var fs = RemoteFileSystemFactory.Create(connection, password.Length > 0 ? password : null, request =>
		{
			var answer = Events.AskAsync("remoteTrust", new JsonObject
			{
				["host"] = request.Host,
				["fingerprint"] = request.Fingerprint,
				["changed"] = request.HasChanged,
			}, TimeSpan.FromMinutes(2), job.Cancellation).GetAwaiter().GetResult();
			return answer == "yes";
		});
		try
		{
			await fs.ConnectAsync(job.Cancellation);
		}
		catch
		{
			await fs.DisposeAsync();
			throw;
		}
		if (fs.NewTrustedFingerprint is { } fingerprint)
			_store.Value.Save(connection with { TrustedFingerprint = fingerprint });
		var id = Guid.NewGuid().ToString("N");
		_sessions[id] = fs;
		return new JsonObject { ["session"] = id, ["path"] = connection.StartPath };
	}

	public static async Task<JsonNode?> CloseAsync(JsonObject args, Job job)
	{
		if (_sessions.TryRemove(args.Required("session"), out var fs))
			await fs.DisposeAsync();
		return null;
	}

	static JsonObject Entry(RemoteEntry e) => new()
	{
		["name"] = e.Name,
		["path"] = e.Path,
		["isDirectory"] = e.IsDirectory,
		["size"] = e.Size,
		["modified"] = e.Modified is { } m ? Json.Iso(m.UtcDateTime) : null,
	};

	public static async Task<JsonNode?> ListAsync(JsonObject args, Job job)
	{
		var entries = await Session(args).ListAsync(RemotePath.Normalize(args.Str("path", "/")), job.Cancellation);
		return Json.Array(entries.OrderByDescending(e => e.IsDirectory).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase), Entry);
	}

	static Progress<RemoteTransferProgress> Reporter(Job job)
		=> new(p => job.Progress(new JsonObject { ["path"] = p.CurrentName, ["done"] = p.FilesDone, ["total"] = p.FilesTotal, ["percent"] = p.Percent }));

	static List<RemoteEntry> Entries(JsonObject args)
		=> args["entries"] is JsonArray array
			? array.OfType<JsonObject>().Select(e => new RemoteEntry(e.Str("name"), e.Str("path"), e.Bool("isDirectory"), e.Long("size"), null)).ToList()
			: [];

	public static async Task<JsonNode?> DownloadAsync(JsonObject args, Job job)
	{
		var created = await RemoteTransfer.DownloadAsync(Session(args), Entries(args), args.Required("target"), Reporter(job), job.Cancellation);
		return created.Count;
	}

	public static async Task<JsonNode?> UploadAsync(JsonObject args, Job job)
	{
		var created = await RemoteTransfer.UploadAsync(Session(args), args.Strings("paths"), args.Required("folder"), Reporter(job), job.Cancellation);
		return created.Count;
	}

	public static async Task<JsonNode?> MakeFolderAsync(JsonObject args, Job job)
	{
		await Session(args).CreateDirectoryAsync(RemotePath.Combine(args.Required("folder"), args.Required("name")), job.Cancellation);
		return null;
	}

	public static async Task<JsonNode?> DeleteAsync(JsonObject args, Job job)
	{
		var fs = Session(args);
		foreach (var entry in Entries(args))
			await fs.DeleteAsync(entry, job.Cancellation);
		return null;
	}

	public static async Task<JsonNode?> RenameAsync(JsonObject args, Job job)
	{
		var path = args.Required("path");
		var parent = RemotePath.GetParent(path) ?? RemotePath.Root;
		await Session(args).RenameAsync(path, RemotePath.Combine(parent, args.Required("name")), job.Cancellation);
		return null;
	}
}
