using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Nexus.Network;
using Nexus.Network.Discovery;
using Nexus.Network.Protocol;
using Nexus.Network.Security;
using Nexus.Network.Shares;
using Nexus.Network.Transfer;

namespace Nexus.Mac.Bridge;

/// <summary>NEXUS local network: discovery, pairing, chat, files, clipboard and shares (Nexus.Network).</summary>
static class NetworkService
{
	static readonly SemaphoreSlim _lock = new(1, 1);
	static LanProfile? _profile;
	static PeerDiscovery? _discovery;
	static LanNode? _node;
	static readonly ConcurrentDictionary<Guid, PeerInfo> _online = new();
	static readonly Lazy<ShareStore> _shares = new(() => new ShareStore(Path.Combine(Json.DataFolder, "Network", "shares.json")));

	static string ProfileFolder => Path.Combine(Json.DataFolder, "Network");

	public static string ReceiveFolder
		=> Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "NEXUS");

	static LanProfile Profile => _profile ??= LanProfile.LoadOrCreate(ProfileFolder);

	public static JsonNode Status()
	{
		var profile = Profile;
		return new JsonObject
		{
			["running"] = _node is not null,
			["enabled"] = profile.IsEnabled,
			["name"] = $"{Environment.UserName} ({Environment.MachineName})",
			["receiveFolder"] = ReceiveFolder,
			["peers"] = Peers(),
		};
	}

	static JsonArray Peers()
	{
		var trusted = Profile.TrustStore.GetAll();
		var list = new Dictionary<Guid, JsonObject>();
		foreach (var peer in trusted)
			list[peer.Id] = new JsonObject { ["id"] = peer.Id.ToString(), ["name"] = peer.DisplayName, ["machine"] = peer.MachineName, ["paired"] = true, ["online"] = false };
		foreach (var peer in _online.Values)
		{
			list[peer.Id] = new JsonObject
			{
				["id"] = peer.Id.ToString(),
				["name"] = peer.DisplayName,
				["machine"] = peer.MachineName,
				["address"] = peer.Address.ToString(),
				["paired"] = trusted.Any(t => t.Id == peer.Id),
				["online"] = true,
			};
		}
		return new JsonArray(list.Values.ToArray<JsonNode?>());
	}

	public static async Task<JsonNode?> StartAsync(JsonObject args, Job job)
	{
		await _lock.WaitAsync(job.Cancellation);
		try
		{
			if (_node is not null)
				return Status();
			var profile = Profile;
			var identity = profile.CreateIdentity();
			var node = new LanNode(identity, new TlsConnectionSecurity(profile.Certificate), profile.TrustStore)
			{
				TransferRequestHandler = OnTransferRequestedAsync,
				PairingRequestHandler = OnPairingRequestedAsync,
				ShareProvider = _shares.Value,
			};
			node.ChatReceived += (_, m) => Events.Emit("chat", new JsonObject { ["peer"] = m.SenderId.ToString(), ["name"] = m.SenderName, ["machine"] = m.SenderMachine, ["text"] = m.Text });
			node.ClipboardReceived += (_, m) => Events.Emit("clipboard", new JsonObject
			{
				["peer"] = m.SenderId.ToString(),
				["name"] = m.SenderName,
				["text"] = m.Content.Text,
				["image"] = m.Content.ImagePng is { } png ? Convert.ToBase64String(png) : null,
			});
			node.TransferReceived += (_, r) => Events.Emit("received", new JsonObject
			{
				["status"] = r.Status.ToString(),
				["count"] = r.Files.Count,
				["folder"] = ReceiveFolder,
				["error"] = r.Error,
			});
			node.ReceiveProgress += (_, p) => Events.Emit("receiving", new JsonObject { ["file"] = p.CurrentFile, ["done"] = p.TransferredBytes, ["total"] = p.TotalBytes });
			node.PeerPaired += (_, p) => Events.Emit("peers", new JsonObject { ["peers"] = Peers() });
			var discovery = new PeerDiscovery(identity);
			discovery.PeerFound += (_, p) => { _online[p.Id] = p; Events.Emit("peers", new JsonObject { ["peers"] = Peers() }); };
			discovery.PeerLost += (_, p) => { _online.TryRemove(p.Id, out PeerInfo? _); Events.Emit("peers", new JsonObject { ["peers"] = Peers() }); };
			try
			{
				node.Start();
				discovery.Start();
			}
			catch
			{
				await discovery.DisposeAsync();
				await node.DisposeAsync();
				throw;
			}
			_node = node;
			_discovery = discovery;
			profile.IsEnabled = true;
			return Status();
		}
		finally
		{
			_lock.Release();
		}
	}

	public static async Task<JsonNode?> StopAsync(JsonObject args, Job job)
	{
		await _lock.WaitAsync(job.Cancellation);
		try
		{
			if (_discovery is not null)
				await _discovery.DisposeAsync();
			if (_node is not null)
				await _node.DisposeAsync();
			_discovery = null;
			_node = null;
			_online.Clear();
			Profile.IsEnabled = false;
			return Status();
		}
		finally
		{
			_lock.Release();
		}
	}

	static (LanNode Node, PeerInfo Peer) Target(JsonObject args)
	{
		var node = _node ?? throw new InvalidOperationException("Le reseau NEXUS est arrete.");
		var id = Guid.Parse(args.Required("peer"));
		return _online.TryGetValue(id, out var peer) ? (node, peer) : throw new InvalidOperationException("Cet appareil n'est pas en ligne.");
	}

	static async Task<string?> OnTransferRequestedAsync(TransferRequest request, CancellationToken cancellationToken)
	{
		var answer = await Events.AskAsync("transferRequest", new JsonObject
		{
			["name"] = request.SenderName,
			["machine"] = request.SenderMachine,
			["count"] = request.Files.Count,
			["size"] = request.TotalLength,
		}, TimeSpan.FromMinutes(5), cancellationToken);
		if (answer != "yes")
			return null;
		Directory.CreateDirectory(ReceiveFolder);
		return ReceiveFolder;
	}

	static async Task<bool> OnPairingRequestedAsync(PairingRequest request, CancellationToken cancellationToken)
	{
		var answer = await Events.AskAsync("pairingRequest", new JsonObject
		{
			["name"] = request.SenderName,
			["machine"] = request.SenderMachine,
			["code"] = request.Code,
		}, TimeSpan.FromMinutes(2), cancellationToken);
		return answer == "yes";
	}

	public static async Task<JsonNode?> PairAsync(JsonObject args, Job job)
	{
		var (node, peer) = Target(args);
		var result = await node.PairAsync(peer, token => Events.AskAsync("pairingCode", new JsonObject { ["name"] = peer.DisplayName, ["machine"] = peer.MachineName }, TimeSpan.FromMinutes(2), token), job.Cancellation);
		Events.Emit("peers", new JsonObject { ["peers"] = Peers() });
		return result.ToString();
	}

	public static JsonNode? Forget(JsonObject args)
	{
		Profile.TrustStore.Forget(Guid.Parse(args.Required("peer")));
		Events.Emit("peers", new JsonObject { ["peers"] = Peers() });
		return null;
	}

	public static async Task<JsonNode?> ChatAsync(JsonObject args, Job job)
	{
		var (node, peer) = Target(args);
		await node.SendChatAsync(peer, args.Required("text"), job.Cancellation);
		return true;
	}

	public static async Task<JsonNode?> SendFilesAsync(JsonObject args, Job job)
	{
		var (node, peer) = Target(args);
		var progress = new Progress<TransferProgress>(p => job.Progress(new JsonObject { ["path"] = p.CurrentFile, ["done"] = p.TransferredBytes, ["total"] = p.TotalBytes }));
		var result = await node.SendFilesAsync(peer, args.Strings("paths"), progress, job.Cancellation);
		return new JsonObject { ["status"] = result.Status.ToString(), ["count"] = result.Files.Count, ["error"] = result.Error };
	}

	public static async Task<JsonNode?> SendClipboardAsync(JsonObject args, Job job)
	{
		var (node, peer) = Target(args);
		var image = args.Str("image");
		await node.SendClipboardAsync(peer, new ClipboardContent(args.Str("text") is { Length: > 0 } t ? t : null, image.Length > 0 ? Convert.FromBase64String(image) : null), job.Cancellation);
		return true;
	}

	// Shares

	public static JsonNode Shares() => new JsonObject
	{
		["shares"] = Json.Array(_shares.Value.Shares, s => new JsonObject
		{
			["id"] = s.Id.ToString(),
			["name"] = s.Name,
			["path"] = s.Path,
			["peers"] = Json.Array(s.AllowedPeers, p => p.ToString()),
		}),
	};

	public static JsonNode? SaveShare(JsonObject args)
	{
		var id = Guid.TryParse(args.Str("id"), out var g) ? g : Guid.NewGuid();
		var peers = args.Strings("peers").Select(Guid.Parse).ToList();
		_shares.Value.Save(new SharedFolder(id, args.Str("name", Path.GetFileName(args.Required("path"))), args.Required("path"), peers));
		return id.ToString();
	}

	public static JsonNode? RemoveShare(JsonObject args)
	{
		_shares.Value.RemoveShare(Guid.Parse(args.Required("id")));
		return null;
	}

	public static async Task<JsonNode?> RemoteSharesAsync(JsonObject args, Job job)
	{
		var (node, peer) = Target(args);
		var shares = await node.ListSharesAsync(peer, job.Cancellation);
		return Json.Array(shares, s => new JsonObject { ["id"] = s.Id.ToString(), ["name"] = s.Name });
	}

	public static async Task<JsonNode?> BrowseAsync(JsonObject args, Job job)
	{
		var (node, peer) = Target(args);
		var folder = args.Str("path").Trim('/');
		var entries = await node.BrowseShareAsync(peer, Guid.Parse(args.Required("share")), folder, false, job.Cancellation);
		return Json.Array(entries, e => Entry(folder, e));
	}

	static JsonObject Entry(string folder, ShareEntry e) => new()
	{
		["path"] = folder.Length > 0 ? folder + "/" + e.RelativePath : e.RelativePath,
		["name"] = e.RelativePath[(e.RelativePath.LastIndexOf('/') + 1)..],
		["isDirectory"] = e.IsFolder,
		["size"] = e.Length,
		["modified"] = Json.Iso(DateTimeOffset.FromUnixTimeMilliseconds(e.Modified).UtcDateTime),
	};

	public static async Task<JsonNode?> DownloadAsync(JsonObject args, Job job)
	{
		var (node, peer) = Target(args);
		var share = Guid.Parse(args.Required("share"));
		var target = args.Required("target");
		var count = 0;
		foreach (var relative in args.Strings("paths"))
		{
			var isFolder = args.Strings("folders").Contains(relative);
			var files = isFolder
				? (await node.BrowseShareAsync(peer, share, relative, true, job.Cancellation)).Where(e => !e.IsFolder).Select(e => relative + "/" + e.RelativePath).ToList()
				: [relative];
			var parent = relative.Contains('/') ? relative[..relative.LastIndexOf('/')] : string.Empty;
			foreach (var file in files)
			{
				job.Progress(new JsonObject { ["path"] = file, ["done"] = count });
				var local = Path.Combine(target, (parent.Length > 0 ? file[(parent.Length + 1)..] : file).Replace('/', Path.DirectorySeparatorChar));
				Directory.CreateDirectory(Path.GetDirectoryName(local)!);
				await node.DownloadShareFileAsync(peer, share, file, local, null, job.Cancellation);
				count++;
			}
		}
		return count;
	}
}
