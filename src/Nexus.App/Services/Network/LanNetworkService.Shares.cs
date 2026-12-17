// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using Nexus.Network;
using Nexus.Network.Protocol;
using Nexus.Network.Shares;
using System.Collections.Concurrent;
using System.IO;

namespace Files.App.Services.Network
{
	public sealed partial class LanNetworkService
	{
		/// <summary>Time between two automatic synchronizations.</summary>
		private static readonly TimeSpan AutoSyncInterval = TimeSpan.FromMinutes(15);

		private readonly ConcurrentDictionary<Guid, PeerInfo> _onlinePeers = new();
		private readonly SemaphoreSlim _syncLock = new(1, 1);
		private ShareStore? _shares;
		private CancellationTokenSource? _autoSyncCts;

		/// <summary>Folders shared by this computer and copies of peers' folders.</summary>
		public ShareStore Shares
			=> _shares ??= new ShareStore(Path.Combine(ProfileFolder, "shares.json"));

		/// <summary>Raised on a worker thread after a subscription was synchronized.</summary>
		public event EventHandler<(ShareSubscription Subscription, SyncResult Result)>? Synchronized;

		/// <summary>Shares a local folder with every paired peer.</summary>
		public SharedFolder ShareFolder(string path)
		{
			var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
			var existing = Shares.Shares.FirstOrDefault(s => string.Equals(s.Path, fullPath, StringComparison.OrdinalIgnoreCase));
			if (existing is not null)
				return existing;

			var name = Path.GetFileName(fullPath);
			var share = new SharedFolder(Guid.NewGuid(), string.IsNullOrEmpty(name) ? fullPath : name, fullPath, []);
			Shares.Save(share);
			return share;
		}

		public Task<IReadOnlyList<ShareInfo>> ListSharesAsync(LanPeerItem peer, CancellationToken cancellationToken)
			=> _node is null || peer.ToPeerInfo() is not { } info
				? throw new InvalidOperationException(Strings.LanPeerOffline.GetLocalizedResource())
				: _node.ListSharesAsync(info, cancellationToken);

		public Task<IReadOnlyList<ShareEntry>> BrowseShareAsync(LanPeerItem peer, Guid shareId, string relativePath, CancellationToken cancellationToken)
			=> _node is null || peer.ToPeerInfo() is not { } info
				? throw new InvalidOperationException(Strings.LanPeerOffline.GetLocalizedResource())
				: _node.BrowseShareAsync(info, shareId, relativePath, false, cancellationToken);

		/// <summary>
		/// Copies a file or a whole folder of a peer's share into <paramref name="destination"/>. Returns the number of files copied.
		/// </summary>
		public async Task<int> DownloadAsync(LanPeerItem peer, Guid shareId, ShareEntry entry, string destination, IProgress<string>? progress, CancellationToken cancellationToken)
		{
			if (_node is null || peer.ToPeerInfo() is not { } info)
				throw new InvalidOperationException(Strings.LanPeerOffline.GetLocalizedResource());

			var name = entry.RelativePath[(entry.RelativePath.LastIndexOf('/') + 1)..];
			if (!entry.IsFolder)
			{
				progress?.Report(name);
				await _node.DownloadShareFileAsync(info, shareId, entry.RelativePath, Nexus.Network.Transfer.TransferPaths.GetAvailablePath(Path.Combine(destination, name)), null, cancellationToken);
				return 1;
			}

			var root = Nexus.Network.Transfer.TransferPaths.GetAvailablePath(Path.Combine(destination, name));
			var files = await _node.BrowseShareAsync(info, shareId, entry.RelativePath, true, cancellationToken);
			Directory.CreateDirectory(root);
			foreach (var file in files)
			{
				progress?.Report(file.RelativePath);
				var target = Nexus.Network.Transfer.TransferPaths.Resolve(root, file.RelativePath);
				await _node.DownloadShareFileAsync(info, shareId, entry.RelativePath + "/" + file.RelativePath, target, null, cancellationToken);
			}

			return files.Count;
		}

		/// <summary>Synchronizes one subscription now; fails if its peer is not online.</summary>
		public async Task<SyncResult> SyncAsync(ShareSubscription subscription, IProgress<string>? progress, CancellationToken cancellationToken)
		{
			if (_node is not { } node || !_onlinePeers.TryGetValue(subscription.PeerId, out var peer))
				throw new InvalidOperationException(Strings.LanPeerOffline.GetLocalizedResource());

			await _syncLock.WaitAsync(cancellationToken);
			try
			{
				var started = DateTimeOffset.UtcNow;
				var result = await ShareSync.RunAsync(node, peer, subscription, progress, cancellationToken);

				// Keep the start time: a local change made during the run is still seen next time
				var current = Shares.Subscriptions.FirstOrDefault(s => s.Id == subscription.Id);
				if (current is not null)
					Shares.Save(current with { LastSync = started });

				Synchronized?.Invoke(this, (subscription, result));
				return result;
			}
			finally
			{
				_syncLock.Release();
			}
		}

		private void StartAutoSync()
		{
			StopAutoSync();
			var cts = new CancellationTokenSource();
			_autoSyncCts = cts;
			_ = Task.Run(() => AutoSyncLoopAsync(cts.Token));
		}

		private void StopAutoSync()
		{
			_autoSyncCts?.Cancel();
			_autoSyncCts?.Dispose();
			_autoSyncCts = null;
		}

		private async Task AutoSyncLoopAsync(CancellationToken cancellationToken)
		{
			try
			{
				// Leave discovery time to find the peers
				await Task.Delay(TimeSpan.FromMinutes(1), cancellationToken);
				using var timer = new PeriodicTimer(AutoSyncInterval);
				do
				{
					foreach (var subscription in Shares.Subscriptions.Where(s => s.AutoSync && _onlinePeers.ContainsKey(s.PeerId)))
					{
						try
						{
							await SyncAsync(subscription, null, cancellationToken);
						}
						catch (Exception ex) when (ex is IOException or InvalidOperationException or System.Net.Sockets.SocketException or InvalidDataException or UnauthorizedAccessException)
						{
							App.Logger.LogInformation(ex, "Automatic synchronization of {Share} failed", subscription.ShareName);
						}
					}
				}
				while (await timer.WaitForNextTickAsync(cancellationToken));
			}
			catch (OperationCanceledException)
			{
			}
		}
	}
}
