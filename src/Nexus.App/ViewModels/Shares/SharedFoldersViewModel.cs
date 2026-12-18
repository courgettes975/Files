// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Services.Network;
using Microsoft.Extensions.Logging;
using Nexus.Network.Protocol;
using Nexus.Network.Shares;
using System.Collections.ObjectModel;
using System.IO;

namespace Files.App.ViewModels.Shares
{
	/// <summary>A folder this computer shares.</summary>
	public sealed class SharedFolderItem(SharedFolder share)
	{
		public SharedFolder Share { get; } = share;

		public string Name
			=> Share.Name;

		public string Path
			=> Share.Path;
	}

	/// <summary>A file or folder of a peer's share.</summary>
	public sealed class RemoteEntryItem(ShareEntry entry, string name)
	{
		public ShareEntry Entry { get; } = entry;

		public string Name { get; } = name;

		public string Glyph
			=> Entry.IsFolder ? "\uE8B7" : "\uE8A5";

		public string SizeText
			=> Entry.IsFolder ? string.Empty : Entry.Length.ToSizeString();

		public string DateText
			=> ShareAccess.FromUnix(Entry.Modified).ToLocalTime().ToString("g");
	}

	/// <summary>A local copy of a peer's share.</summary>
	public sealed class SubscriptionItem(ShareSubscription subscription)
	{
		public ShareSubscription Subscription { get; } = subscription;

		public string Title
			=> $"{Subscription.ShareName} ({Subscription.PeerName})";

		public string Folder
			=> Subscription.LocalFolder;

		public string LastSyncText
			=> Subscription.LastSync is { } last
				? string.Format(Strings.SharesLastSync.GetLocalizedResource(), last.ToLocalTime().ToString("g"))
				: Strings.SharesNeverSynced.GetLocalizedResource();

		public bool AutoSync
			=> Subscription.AutoSync;
	}

	/// <summary>
	/// View model of the shared folders window: local shares, peers' shares and local copies.
	/// </summary>
	public sealed partial class SharedFoldersViewModel : ObservableObject, IDisposable
	{
		private readonly LanNetworkService _service;
		private readonly List<LanPeerItem> _peers = [];
		private CancellationTokenSource? _cts;

		public SharedFoldersViewModel(LanNetworkService service)
		{
			_service = service;
			_service.Shares.Changed += Shares_Changed;
			Refresh();
			RefreshPeers();
		}

		public ObservableCollection<SharedFolderItem> MyShares { get; } = [];

		public ObservableCollection<string> PeerNames { get; } = [];

		public ObservableCollection<string> RemoteShareNames { get; } = [];

		public ObservableCollection<RemoteEntryItem> Entries { get; } = [];

		public ObservableCollection<SubscriptionItem> Subscriptions { get; } = [];

		private List<ShareInfo> _remoteShares = [];

		public bool IsNetworkOn
			=> _service.IsRunning;

		private int _PeerIndex = -1;
		public int PeerIndex
		{
			get => _PeerIndex;
			set
			{
				if (SetProperty(ref _PeerIndex, value))
					_ = LoadSharesAsync();
			}
		}

		private int _ShareIndex = -1;
		public int ShareIndex
		{
			get => _ShareIndex;
			set
			{
				if (SetProperty(ref _ShareIndex, value))
				{
					CurrentPath = string.Empty;
					_ = BrowseAsync();
				}
			}
		}

		private string _CurrentPath = string.Empty;
		/// <summary>Folder shown inside the selected share, with '/' separators.</summary>
		public string CurrentPath
		{
			get => _CurrentPath;
			private set
			{
				if (SetProperty(ref _CurrentPath, value))
					OnPropertyChanged(nameof(LocationText));
			}
		}

		public string LocationText
			=> SelectedShare is null ? string.Empty : SelectedShare.Name + (CurrentPath.Length == 0 ? string.Empty : "/" + CurrentPath);

		private string _Status = string.Empty;
		public string Status
		{
			get => _Status;
			set => SetProperty(ref _Status, value);
		}

		private bool _IsBusy;
		public bool IsBusy
		{
			get => _IsBusy;
			private set => SetProperty(ref _IsBusy, value);
		}

		private LanPeerItem? SelectedPeer
			=> PeerIndex >= 0 && PeerIndex < _peers.Count ? _peers[PeerIndex] : null;

		private ShareInfo? SelectedShare
			=> ShareIndex >= 0 && ShareIndex < _remoteShares.Count ? _remoteShares[ShareIndex] : null;

		public void AddShare(string folder)
		{
			var share = _service.ShareFolder(folder);
			Status = string.Format(Strings.SharesShared.GetLocalizedResource(), share.Name);
		}

		public void RemoveShare(SharedFolderItem item)
			=> _service.Shares.RemoveShare(item.Share.Id);

		/// <summary>Lists the paired peers that are online.</summary>
		public void RefreshPeers()
		{
			_peers.Clear();
			_peers.AddRange(_service.Peers.Where(p => p.IsPaired && p.IsOnline));
			PeerNames.Clear();
			foreach (var peer in _peers)
				PeerNames.Add(peer.Title);

			OnPropertyChanged(nameof(IsNetworkOn));
			if (!_service.IsRunning)
				Status = Strings.SharesNetworkOff.GetLocalizedResource();
			else if (_peers.Count == 0)
				Status = Strings.SharesNoPeer.GetLocalizedResource();

			_PeerIndex = -1;
			OnPropertyChanged(nameof(PeerIndex));
			PeerIndex = _peers.Count > 0 ? 0 : -1;
		}

		public async Task OpenAsync(RemoteEntryItem item)
		{
			if (!item.Entry.IsFolder)
				return;

			CurrentPath = CombinePath(CurrentPath, item.Entry.RelativePath);
			await BrowseAsync();
		}

		public async Task UpAsync()
		{
			if (CurrentPath.Length == 0)
				return;

			var index = CurrentPath.LastIndexOf('/');
			CurrentPath = index < 0 ? string.Empty : CurrentPath[..index];
			await BrowseAsync();
		}

		/// <summary>Copies the selected items into <paramref name="destination"/>.</summary>
		public async Task DownloadAsync(IReadOnlyList<RemoteEntryItem> items, string destination)
		{
			if (SelectedPeer is not { } peer || SelectedShare is not { } share || items.Count == 0)
				return;

			var count = 0;
			await RunAsync(async token =>
			{
				var progress = new Progress<string>(name => Status = string.Format(Strings.SharesDownloading.GetLocalizedResource(), name));
				foreach (var item in items)
				{
					var entry = new ShareEntry
					{
						RelativePath = CombinePath(CurrentPath, item.Entry.RelativePath),
						IsFolder = item.Entry.IsFolder,
						Length = item.Entry.Length,
						Modified = item.Entry.Modified,
					};
					count += await _service.DownloadAsync(peer, share.Id, entry, destination, progress, token);
				}

				Status = string.Format(Strings.SharesDownloaded.GetLocalizedResource(), count, destination);
			});
		}

		/// <summary>Keeps <paramref name="localFolder"/> as a copy of the selected share, and copies it now.</summary>
		public async Task SubscribeAsync(string localFolder)
		{
			if (SelectedPeer is not { } peer || SelectedShare is not { } share)
				return;

			var subscription = new ShareSubscription(Guid.NewGuid(), peer.Id, peer.DisplayName, share.Id, share.Name, localFolder);
			_service.Shares.Save(subscription);
			await SyncAsync(subscription);
		}

		public async Task SyncAsync(ShareSubscription subscription)
		{
			await RunAsync(async token =>
			{
				var progress = new Progress<string>(name => Status = string.Format(Strings.SharesDownloading.GetLocalizedResource(), name));
				var result = await _service.SyncAsync(subscription, progress, token);
				Status = result.Failed > 0
					? string.Format(Strings.SharesSyncFailed.GetLocalizedResource(), result.Changed, result.Failed, result.Errors.FirstOrDefault())
					: string.Format(Strings.SharesSyncDone.GetLocalizedResource(), result.Downloaded, result.Conflicts);
			});
		}

		public void ToggleAutoSync(SubscriptionItem item)
			=> _service.Shares.Save(item.Subscription with { AutoSync = !item.Subscription.AutoSync });

		public void RemoveSubscription(SubscriptionItem item)
			=> _service.Shares.RemoveSubscription(item.Subscription.Id);

		public void Cancel()
			=> _cts?.Cancel();

		private async Task LoadSharesAsync()
		{
			_remoteShares = [];
			RemoteShareNames.Clear();
			Entries.Clear();
			if (SelectedPeer is not { } peer)
				return;

			await RunAsync(async token =>
			{
				_remoteShares = (await _service.ListSharesAsync(peer, token)).ToList();
				foreach (var share in _remoteShares)
					RemoteShareNames.Add(share.Name);

				Status = _remoteShares.Count == 0 ? string.Format(Strings.SharesPeerHasNone.GetLocalizedResource(), peer.DisplayName) : string.Empty;
				_ShareIndex = -1;
				ShareIndex = _remoteShares.Count > 0 ? 0 : -1;
			});
		}

		private async Task BrowseAsync()
		{
			Entries.Clear();
			OnPropertyChanged(nameof(LocationText));
			if (SelectedPeer is not { } peer || SelectedShare is not { } share)
				return;

			await RunAsync(async token =>
			{
				var entries = await _service.BrowseShareAsync(peer, share.Id, CurrentPath, token);
				foreach (var entry in entries.OrderByDescending(e => e.IsFolder).ThenBy(e => e.RelativePath, StringComparer.CurrentCultureIgnoreCase))
					Entries.Add(new RemoteEntryItem(entry, entry.RelativePath));
			});
		}

		private async Task RunAsync(Func<CancellationToken, Task> work)
		{
			_cts?.Cancel();
			var cts = new CancellationTokenSource();
			_cts = cts;
			IsBusy = true;
			try
			{
				await work(cts.Token);
			}
			catch (OperationCanceledException)
			{
				Status = Strings.SharesCancelled.GetLocalizedResource();
			}
			catch (Exception ex)
			{
				// A peer can answer anything: a bad reply fails this request, never the app
				App.Logger.LogInformation(ex, "Shared folder request failed");
				Status = ex.Message;
			}
			finally
			{
				if (ReferenceEquals(_cts, cts))
				{
					IsBusy = false;
					_cts = null;
				}

				cts.Dispose();
			}
		}

		private void Shares_Changed(object? sender, EventArgs e)
			=> MainWindow.Instance.DispatcherQueue.TryEnqueue(Refresh);

		private void Refresh()
		{
			MyShares.Clear();
			foreach (var share in _service.Shares.Shares.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase))
				MyShares.Add(new SharedFolderItem(share));

			Subscriptions.Clear();
			foreach (var subscription in _service.Shares.Subscriptions.OrderBy(s => s.ShareName, StringComparer.CurrentCultureIgnoreCase))
				Subscriptions.Add(new SubscriptionItem(subscription));
		}

		private static string CombinePath(string folder, string name)
			=> folder.Length == 0 ? name : folder + "/" + name;

		public void Dispose()
		{
			_service.Shares.Changed -= Shares_Changed;
			_cts?.Cancel();
		}
	}
}
