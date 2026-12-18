using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Nexus.Security.Shred;
using Nexus.Security.Vault;

namespace Nexus.Mac.Bridge;

/// <summary>Encrypted vaults and secure erase (Nexus.Security).</summary>
static class SecurityService
{
	static readonly ConcurrentDictionary<string, EncryptedVault> _open = new();

	static EncryptedVault Vault(JsonObject args)
		=> _open.TryGetValue(args.Required("vault"), out var vault) && !vault.IsDisposed ? vault : throw new InvalidOperationException("Coffre ferme");

	static JsonObject Opened(EncryptedVault vault)
	{
		var id = Guid.NewGuid().ToString("N");
		_open[id] = vault;
		return new JsonObject { ["vault"] = id, ["folder"] = vault.Folder, ["entries"] = Entries(vault) };
	}

	static JsonArray Entries(EncryptedVault vault) => Json.Array(vault.Entries, entry => new JsonObject
	{
		["id"] = entry.Id,
		["path"] = entry.Path,
		["size"] = entry.Size,
		["modified"] = Json.Iso(entry.Modified.UtcDateTime),
		["added"] = Json.Iso(entry.Added.UtcDateTime),
	});

	public static JsonNode IsVault(JsonObject args) => EncryptedVault.IsVault(args.Required("folder"));

	public static async Task<JsonNode?> CreateAsync(JsonObject args, Job job)
	{
		var folder = args.Required("folder");
		var password = args.Required("password");
		return Opened(await Task.Run(() => EncryptedVault.Create(folder, password), job.Cancellation));
	}

	public static async Task<JsonNode?> OpenAsync(JsonObject args, Job job)
	{
		var folder = args.Required("folder");
		var password = args.Required("password");
		return Opened(await Task.Run(() => EncryptedVault.Open(folder, password), job.Cancellation));
	}

	public static JsonNode? Close(JsonObject args)
	{
		if (_open.TryRemove(args.Required("vault"), out var vault))
			vault.Dispose();
		return null;
	}

	public static JsonNode List(JsonObject args) => Entries(Vault(args));

	public static async Task<JsonNode?> AddAsync(JsonObject args, Job job)
	{
		var vault = Vault(args);
		var prefix = args.Str("prefix").Trim('/');
		var added = 0;
		foreach (var source in args.Strings("paths"))
		{
			job.Cancellation.ThrowIfCancellationRequested();
			var name = Path.GetFileName(source.TrimEnd('/'));
			var target = prefix.Length > 0 ? prefix + "/" + name : name;
			job.Progress(new JsonObject { ["current"] = name });
			if (Directory.Exists(source))
				added += (await vault.AddFolderAsync(source, target, null, job.Cancellation)).Count;
			else
			{
				await vault.AddFileAsync(source, target, null, job.Cancellation);
				added++;
			}
		}
		return new JsonObject { ["added"] = added, ["entries"] = Entries(vault) };
	}

	public static async Task<JsonNode?> ExtractAsync(JsonObject args, Job job)
	{
		var vault = Vault(args);
		var destination = args.Required("destination");
		var ids = args.Strings("ids").ToHashSet();
		var count = 0;
		foreach (var entry in vault.Entries.Where(e => ids.Contains(e.Id)).ToList())
		{
			job.Progress(new JsonObject { ["current"] = entry.Name });
			var target = Path.Combine(destination, entry.Name);
			await vault.ExtractAsync(entry, target, null, job.Cancellation);
			count++;
		}
		foreach (var folder in args.Strings("folders"))
			count += await vault.ExtractFolderAsync(folder, Path.Combine(destination, folder[(folder.LastIndexOf('/') + 1)..]), null, job.Cancellation);
		return count;
	}

	public static JsonNode Remove(JsonObject args)
	{
		var vault = Vault(args);
		var ids = args.Strings("ids").ToHashSet();
		foreach (var entry in vault.Entries.Where(e => ids.Contains(e.Id)).ToList())
			vault.Remove(entry);
		return Entries(vault);
	}

	public static JsonNode Rename(JsonObject args)
	{
		var vault = Vault(args);
		var entry = vault.Entries.First(e => e.Id == args.Required("id"));
		vault.Rename(entry, args.Required("path"));
		return Entries(vault);
	}

	public static async Task<JsonNode?> ChangePasswordAsync(JsonObject args, Job job)
	{
		var vault = Vault(args);
		var current = args.Required("current");
		var next = args.Required("password");
		await Task.Run(() => vault.ChangePassword(current, next), job.Cancellation);
		return true;
	}

	public static async Task<JsonNode?> ShredAsync(JsonObject args, Job job)
	{
		var progress = new Progress<ShredProgress>(p => job.Progress(new JsonObject { ["done"] = p.FilesDone, ["total"] = p.FilesTotal, ["path"] = p.CurrentPath }));
		var result = await SecureEraser.EraseAsync(args.Strings("paths"), Math.Clamp(args.Int("passes", 1), 1, 7), progress, job.Cancellation);
		return new JsonObject
		{
			["erased"] = result.FilesErased,
			["folders"] = result.FoldersRemoved,
			["failures"] = Json.Array(result.Failures, f => $"{f.Path} : {f.Error}"),
		};
	}
}
