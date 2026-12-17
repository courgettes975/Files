// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using Nexus.Network;
using Nexus.Network.Discovery;
using Nexus.Network.Security;
using Nexus.Network.Transfer;
using System.Collections.ObjectModel;
using System.IO;
using Windows.Storage;

namespace Files.App.Services.Network
{
	/// <summary>
	/// Runs the LAN features of NEXUS: peer discovery, pairing, chat and file transfer.
	/// Collections are only changed on the UI thread.
	/// </summary>
	public sealed partial class LanNetworkService : ObservableObject
	{
		private readonly SemaphoreSlim _startLock = new(1, 1);

		private LanProfile? _profile;
		private PeerDiscovery? _discovery;
		private LanNode? _node;

		/// <summary>Raised on the UI thread when a request needs the user; the app shows the network window.</summary>
		public event EventHandler? AttentionRequested;

		public ObservableCollection<LanPeerItem> Peers { get; } = [];

		public ObservableCollection<LanRequestItem> PendingRequests { get; } = [];

		private bool _IsRunning;
		public bool IsRunning
		{
			get => _IsRunning;
			private set => SetProperty(ref _IsRunning, value);
		}

		public string LocalName
			=> $"{Environment.UserName} ({Environment.MachineName})";

		/// <summary>Folder where received files are saved.</summary>
		public static string ReceiveFolder
			=> Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "NEXUS");

		private static string ProfileFolder
			=> Path.Combine(ApplicationData.Current.LocalFolder.Path, "Network");

		private static DispatcherQueue Dispatcher
			=> MainWindow.Instance.DispatcherQueue;

		/// <summary>Starts the network features if the user turned them on before.</summary>
		public async Task StartIfEnabledAsync()
		{
			var profile = await Task.Run(() => LanProfile.LoadOrCreate(ProfileFolder));
			_profile ??= profile;
			if (_profile.IsEnabled)
				await StartAsync();
		}

		/// <summary>Turns the network features on, and keeps them on at the next launches.</summary>
		public async Task StartAsync()
		{
			await _startLock.WaitAsync();
			try
			{
				if (_node is not null)
					return;

				_profile ??= await Task.Run(() => LanProfile.LoadOrCreate(ProfileFolder));
				var identity = _profile.CreateIdentity();

				var node = new LanNode(identity, new TlsConnectionSecurity(_profile.Certificate), _profile.TrustStore)
				{
					TransferRequestHandler = OnTransferRequestedAsync,
					PairingRequestHandler = OnPairingRequestedAsync,
					ShareProvider = Shares,
				};
				node.ChatReceived += Node_ChatReceived;
				if (ReceiveClipboard)
					node.ClipboardReceived += Node_ClipboardReceived;
				node.TransferReceived += Node_TransferReceived;
				node.PeerPaired += Node_PeerPaired;

				var discovery = new PeerDiscovery(identity);
				discovery.PeerFound += Discovery_PeerFound;
				discovery.PeerLost += Discovery_PeerLost;

				try
				{
					node.Start();
					discovery.Start();
				}
				catch (System.Net.Sockets.SocketException ex)
				{
					App.Logger.LogWarning(ex, "LAN network could not start");
					await discovery.DisposeAsync();
					await node.DisposeAsync();
					throw;
				}

				_node = node;
				_discovery = discovery;
				_profile.IsEnabled = true;
				StartAutoSync();
				Dispatcher.TryEnqueue(ApplyAutoShareClipboard);

				var trustedPeers = _profile.TrustStore.GetAll();
				Dispatcher.TryEnqueue(() =>
				{
					foreach (var trusted in trustedPeers)
						GetOrAddPeer(trusted.Id, trusted.DisplayName, trusted.MachineName).IsPaired = true;

					IsRunning = true;
				});
			}
			finally
			{
				_startLock.Release();
			}
		}

		/// <summary>Turns the network features off, also for the next launches.</summary>
		public async Task StopAsync()
		{
			await _startLock.WaitAsync();
			try
			{
				StopAutoSync();
				if (_discovery is not null)
					await _discovery.DisposeAsync();
				if (_node is not null)
					await _node.DisposeAsync();

				_discovery = null;
				_node = null;
				Dispatcher.TryEnqueue(ApplyAutoShareClipboard);
				if (_profile is not null)
					_profile.IsEnabled = false;

				Dispatcher.TryEnqueue(() =>
				{
					IsRunning = false;
					foreach (var peer in Peers)
						peer.IsOnline = false;
				});
			}
			finally
			{
				_startLock.Release();
			}
		}

		public async Task SendChatAsync(LanPeerItem peer, string text)
		{
			if (_node is null || peer.ToPeerInfo() is not { } info)
				throw new InvalidOperationException(Strings.LanPeerOffline.GetLocalizedResource());

			await _node.SendChatAsync(info, text);
			peer.Messages.Add(new(Environment.UserName, text, DateTimeOffset.Now, true));
		}

		public async Task<TransferResult> SendFilesAsync(LanPeerItem peer, IReadOnlyList<string> paths, IProgress<TransferProgress>? progress, CancellationToken cancellationToken)
		{
			if (_node is null || peer.ToPeerInfo() is not { } info)
				throw new InvalidOperationException(Strings.LanPeerOffline.GetLocalizedResource());

			var result = await _node.SendFilesAsync(info, paths, progress, cancellationToken);
			if (result.Status == TransferStatus.Completed)
				peer.Messages.Add(new(Environment.UserName, string.Format(Strings.LanFilesSent.GetLocalizedResource(), result.Files.Count), DateTimeOffset.Now, true));

			return result;
		}

		public Task<PairingResult> PairAsync(LanPeerItem peer, Func<CancellationToken, Task<string?>> codeProvider, CancellationToken cancellationToken)
		{
			if (_node is null || peer.ToPeerInfo() is not { } info)
				return Task.FromResult(PairingResult.Failed);

			return _node.PairAsync(info, codeProvider, cancellationToken);
		}

		public void Forget(LanPeerItem peer)
		{
			_profile?.TrustStore.Forget(peer.Id);
			peer.IsPaired = false;
			if (!peer.IsOnline)
				Peers.Remove(peer);
		}

		private LanPeerItem GetOrAddPeer(Guid id, string displayName, string machineName)
		{
			var item = Peers.FirstOrDefault(p => p.Id == id);
			if (item is null)
			{
				item = new LanPeerItem(id, displayName, machineName);
				Peers.Add(item);
			}

			return item;
		}

		private void Discovery_PeerFound(object? sender, PeerInfo peer)
		{
			_onlinePeers[peer.Id] = peer;
			Dispatcher.TryEnqueue(() =>
			{
				var item = GetOrAddPeer(peer.Id, peer.DisplayName, peer.MachineName);
				item.DisplayName = peer.DisplayName;
				item.MachineName = peer.MachineName;
				item.Address = peer.Address;
				item.Port = peer.Port;
				item.IsOnline = true;
				item.IsPaired = _profile?.TrustStore.GetAll().Any(t => t.Id == peer.Id) ?? false;
			});
		}

		private void Discovery_PeerLost(object? sender, PeerInfo peer)
		{
			_onlinePeers.TryRemove(peer.Id, out _);
			Dispatcher.TryEnqueue(() =>
			{
				var item = Peers.FirstOrDefault(p => p.Id == peer.Id);
				if (item is null)
					return;

				item.IsOnline = false;
				if (!item.IsPaired && item.Messages.Count == 0)
					Peers.Remove(item);
			});
		}

		private void Node_PeerPaired(object? sender, TrustedPeer peer)
		{
			Dispatcher.TryEnqueue(() =>
			{
				var item = GetOrAddPeer(peer.Id, peer.DisplayName, peer.MachineName);
				item.IsPaired = true;
			});
		}

		private void Node_ChatReceived(object? sender, ChatMessage message)
		{
			Dispatcher.TryEnqueue(() =>
			{
				var item = GetOrAddPeer(message.SenderId, message.SenderName, message.SenderMachine);
				item.Address ??= message.SenderAddress;
				item.Messages.Add(new(message.SenderName, message.Text, message.ReceivedAt, false));
				item.UnreadCount++;
			});

			ShowToast(string.Format(Strings.LanChatNotificationTitle.GetLocalizedResource(), message.SenderName, message.SenderMachine), message.Text);
		}

		private void Node_TransferReceived(object? sender, TransferResult result)
		{
			if (result.Status == TransferStatus.Completed)
				ShowToast(Strings.LanFilesReceivedTitle.GetLocalizedResource(), string.Format(Strings.LanFilesReceivedBody.GetLocalizedResource(), result.Files.Count, ReceiveFolder));
			else if (result.Status == TransferStatus.Failed)
				ShowToast(Strings.LanTransferFailedTitle.GetLocalizedResource(), result.Error ?? string.Empty);
		}

		private async Task<string?> OnTransferRequestedAsync(TransferRequest request, CancellationToken cancellationToken)
		{
			var title = string.Format(Strings.LanTransferRequestTitle.GetLocalizedResource(), request.SenderName, request.SenderMachine);
			var message = string.Format(Strings.LanTransferRequestBody.GetLocalizedResource(), request.Files.Count, request.TotalLength.ToSizeString());
			var accepted = await AskUserAsync(new LanRequestItem(title, message, null), cancellationToken);

			return accepted ? ReceiveFolder : null;
		}

		private Task<bool> OnPairingRequestedAsync(PairingRequest request, CancellationToken cancellationToken)
		{
			var title = string.Format(Strings.LanPairingRequestTitle.GetLocalizedResource(), request.SenderName, request.SenderMachine);
			var message = Strings.LanPairingRequestBody.GetLocalizedResource();

			return AskUserAsync(new LanRequestItem(title, message, request.Code), cancellationToken);
		}

		private async Task<bool> AskUserAsync(LanRequestItem request, CancellationToken cancellationToken)
		{
			Dispatcher.TryEnqueue(() =>
			{
				PendingRequests.Add(request);
				AttentionRequested?.Invoke(this, EventArgs.Empty);
			});
			ShowToast(request.Title, request.Message);

			try
			{
				return await request.WaitForAnswerAsync(cancellationToken);
			}
			finally
			{
				Dispatcher.TryEnqueue(() => PendingRequests.Remove(request));
			}
		}

		private static void ShowToast(string title, string body)
		{
			try
			{
				var notification = new AppNotificationBuilder()
					.AddText(title)
					.AddText(body)
					.BuildNotification();
				AppNotificationManager.Default.Show(notification);
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "Could not show the LAN notification");
			}
		}
	}
}
