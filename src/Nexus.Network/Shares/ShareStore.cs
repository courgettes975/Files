// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nexus.Network.Shares;

/// <summary>
/// Saves the shared folders and the subscriptions to peers' folders in one JSON file.
/// </summary>
public sealed class ShareStore : IShareProvider
{
	private readonly Lock _lock = new();
	private readonly string _path;
	private ShareSettings _settings;

	public ShareStore(string path)
	{
		_path = path;
		_settings = Load(path);
	}

	public event EventHandler? Changed;

	public IReadOnlyList<SharedFolder> Shares
	{
		get
		{
			lock (_lock)
				return _settings.Shares.ToList();
		}
	}

	public IReadOnlyList<ShareSubscription> Subscriptions
	{
		get
		{
			lock (_lock)
				return _settings.Subscriptions.ToList();
		}
	}

	public IReadOnlyList<SharedFolder> GetShares(Guid peerId)
	{
		lock (_lock)
			return _settings.Shares.Where(s => s.IsAllowed(peerId)).ToList();
	}

	/// <summary>Adds or replaces a share, by id.</summary>
	public void Save(SharedFolder share)
		=> Update(s => s with { Shares = [.. s.Shares.Where(x => x.Id != share.Id), share] });

	public void RemoveShare(Guid id)
		=> Update(s => s with { Shares = s.Shares.Where(x => x.Id != id).ToList() });

	/// <summary>Adds or replaces a subscription, by id.</summary>
	public void Save(ShareSubscription subscription)
		=> Update(s => s with { Subscriptions = [.. s.Subscriptions.Where(x => x.Id != subscription.Id), subscription] });

	public void RemoveSubscription(Guid id)
		=> Update(s => s with { Subscriptions = s.Subscriptions.Where(x => x.Id != id).ToList() });

	private void Update(Func<ShareSettings, ShareSettings> change)
	{
		lock (_lock)
		{
			_settings = change(_settings);
			Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
			var temporary = _path + ".tmp";
			File.WriteAllText(temporary, JsonSerializer.Serialize(_settings, ShareJsonContext.Default.ShareSettings));
			File.Move(temporary, _path, true);
		}

		Changed?.Invoke(this, EventArgs.Empty);
	}

	private static ShareSettings Load(string path)
	{
		try
		{
			if (File.Exists(path))
				return JsonSerializer.Deserialize(File.ReadAllText(path), ShareJsonContext.Default.ShareSettings) ?? new ShareSettings([], []);
		}
		catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
		{
		}

		return new ShareSettings([], []);
	}
}

public sealed record ShareSettings(List<SharedFolder> Shares, List<ShareSubscription> Subscriptions);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(ShareSettings))]
internal sealed partial class ShareJsonContext : JsonSerializerContext
{
}
