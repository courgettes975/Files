// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Services.Network;
using Microsoft.Extensions.Logging;
using Nexus.Network.Transfer;
using System.IO;
using System.Windows.Input;

namespace Files.App.ViewModels.Network
{
	/// <summary>
	/// View model of the NEXUS local network window: peers, pairing, chat and sending files.
	/// </summary>
	public sealed partial class LanNetworkViewModel : ObservableObject
	{
		private TaskCompletionSource<string?>? _pairingCode;
		private CancellationTokenSource? _transferCancellation;

		public LanNetworkViewModel(LanNetworkService service)
		{
			Service = service;
			Service.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(LanNetworkService.IsRunning))
					RefreshState();
			};

			EnableCommand = new AsyncRelayCommand(EnableAsync);
			DisableCommand = new AsyncRelayCommand(Service.StopAsync);
			PairCommand = new AsyncRelayCommand(PairAsync);
			SubmitCodeCommand = new RelayCommand(() => _pairingCode?.TrySetResult(CodeText));
			CancelPairingCommand = new RelayCommand(() => _pairingCode?.TrySetResult(null));
			ForgetCommand = new RelayCommand(Forget);
			SendMessageCommand = new AsyncRelayCommand(SendMessageAsync);
			SendClipboardCommand = new AsyncRelayCommand(SendClipboardAsync);
			SendFilesCommand = new AsyncRelayCommand(SendFilesAsync);
			CancelTransferCommand = new RelayCommand(() => _transferCancellation?.Cancel());
			OpenReceiveFolderCommand = new AsyncRelayCommand(OpenReceiveFolderAsync);
		}

		public LanNetworkService Service { get; }

		private LanPeerItem? _SelectedPeer;
		public LanPeerItem? SelectedPeer
		{
			get => _SelectedPeer;
			set
			{
				if (_SelectedPeer is not null)
					_SelectedPeer.PropertyChanged -= SelectedPeer_PropertyChanged;

				if (SetProperty(ref _SelectedPeer, value))
				{
					if (value is not null)
					{
						value.UnreadCount = 0;
						value.PropertyChanged += SelectedPeer_PropertyChanged;
					}

					StatusText = string.Empty;
					RefreshState();
				}
			}
		}

		private string _MessageText = string.Empty;
		public string MessageText
		{
			get => _MessageText;
			set => SetProperty(ref _MessageText, value);
		}

		private string _CodeText = string.Empty;
		public string CodeText
		{
			get => _CodeText;
			set => SetProperty(ref _CodeText, value);
		}

		private bool _IsPairing;
		public bool IsPairing
		{
			get => _IsPairing;
			private set
			{
				if (SetProperty(ref _IsPairing, value))
					RefreshState();
			}
		}

		private bool _IsTransferring;
		public bool IsTransferring
		{
			get => _IsTransferring;
			private set
			{
				if (SetProperty(ref _IsTransferring, value))
					RefreshState();
			}
		}

		private double _TransferPercent;
		public double TransferPercent
		{
			get => _TransferPercent;
			private set => SetProperty(ref _TransferPercent, value);
		}

		private string _StatusText = string.Empty;
		public string StatusText
		{
			get => _StatusText;
			private set => SetProperty(ref _StatusText, value);
		}

		private IReadOnlyList<string> _FilesToSend = [];
		/// <summary>Files chosen in the explorer, sent to the peer the user picks.</summary>
		public IReadOnlyList<string> FilesToSend
		{
			get => _FilesToSend;
			set
			{
				if (SetProperty(ref _FilesToSend, value))
				{
					OnPropertyChanged(nameof(FilesToSendText));
					RefreshState();
				}
			}
		}

		public string FilesToSendText
			=> FilesToSend.Count == 0
				? string.Empty
				: string.Format(Strings.LanFilesToSend.GetLocalizedResource(), FilesToSend.Count, string.Join(", ", FilesToSend.Take(3).Select(Path.GetFileName)) + (FilesToSend.Count > 3 ? ", ..." : string.Empty));

		public bool HasFilesToSend
			=> FilesToSend.Count > 0;

		public bool IsDisabled
			=> !Service.IsRunning;

		public bool HasSelectedPeer
			=> SelectedPeer is not null;

		public bool CanPair
			=> Service.IsRunning && SelectedPeer is { IsOnline: true, IsPaired: false } && !IsPairing;

		public bool CanForget
			=> SelectedPeer is { IsPaired: true } && !IsPairing;

		public bool CanChat
			=> Service.IsRunning && SelectedPeer is { IsOnline: true, IsPaired: true };

		public bool CanSendFiles
			=> CanChat && HasFilesToSend && !IsTransferring;

		public ICommand EnableCommand { get; }

		public ICommand DisableCommand { get; }

		public ICommand PairCommand { get; }

		public ICommand SubmitCodeCommand { get; }

		public ICommand CancelPairingCommand { get; }

		public ICommand ForgetCommand { get; }

		public ICommand SendMessageCommand { get; }

		public ICommand SendClipboardCommand { get; }

		public ICommand SendFilesCommand { get; }

		public ICommand CancelTransferCommand { get; }

		public ICommand OpenReceiveFolderCommand { get; }

		private void SelectedPeer_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(LanPeerItem.IsOnline) or nameof(LanPeerItem.IsPaired))
				RefreshState();
			else if (e.PropertyName is nameof(LanPeerItem.UnreadCount) && SelectedPeer is { UnreadCount: > 0 } peer)
				peer.UnreadCount = 0;
		}

		private void RefreshState()
		{
			OnPropertyChanged(nameof(IsDisabled));
			OnPropertyChanged(nameof(HasSelectedPeer));
			OnPropertyChanged(nameof(CanPair));
			OnPropertyChanged(nameof(CanForget));
			OnPropertyChanged(nameof(CanChat));
			OnPropertyChanged(nameof(CanSendFiles));
		}

		private async Task EnableAsync()
		{
			try
			{
				await Service.StartAsync();
				StatusText = string.Empty;
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "LAN network could not start");
				StatusText = string.Format(Strings.LanStartFailed.GetLocalizedResource(), ex.Message);
			}
		}

		private async Task PairAsync()
		{
			if (SelectedPeer is not { } peer)
				return;

			CodeText = string.Empty;
			_pairingCode = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
			var codeSource = _pairingCode;
			IsPairing = true;
			StatusText = string.Format(Strings.LanPairingEnterCode.GetLocalizedResource(), peer.Title);

			try
			{
				var result = await Service.PairAsync(peer, async ct =>
				{
					using var registration = ct.Register(() => codeSource.TrySetResult(null));
					return await codeSource.Task;
				}, CancellationToken.None);

				StatusText = result switch
				{
					PairingResult.Paired => Strings.LanPairingDone.GetLocalizedResource(),
					PairingResult.WrongCode => Strings.LanPairingWrongCode.GetLocalizedResource(),
					PairingResult.Rejected => Strings.LanPairingRejected.GetLocalizedResource(),
					PairingResult.Cancelled => string.Empty,
					_ => Strings.LanPairingFailed.GetLocalizedResource(),
				};
			}
			finally
			{
				_pairingCode = null;
				IsPairing = false;
			}
		}

		private void Forget()
		{
			if (SelectedPeer is { } peer)
			{
				Service.Forget(peer);
				RefreshState();
			}
		}

		private async Task SendMessageAsync()
		{
			if (SelectedPeer is not { } peer || string.IsNullOrWhiteSpace(MessageText))
				return;

			try
			{
				await Service.SendChatAsync(peer, MessageText.Trim());
				MessageText = string.Empty;
				StatusText = string.Empty;
			}
			catch (Exception ex)
			{
				StatusText = string.Format(Strings.LanSendFailed.GetLocalizedResource(), ex.Message);
			}
		}

		private async Task SendClipboardAsync()
		{
			if (SelectedPeer is not { } peer)
				return;

			try
			{
				StatusText = await Service.SendClipboardAsync(peer, CancellationToken.None);
			}
			catch (Exception ex)
			{
				StatusText = string.Format(Strings.LanSendFailed.GetLocalizedResource(), ex.Message);
			}
		}

		private async Task SendFilesAsync()
		{
			if (SelectedPeer is not { } peer || FilesToSend.Count == 0)
				return;

			_transferCancellation = new CancellationTokenSource();
			IsTransferring = true;
			TransferPercent = 0;
			StatusText = string.Format(Strings.LanWaitingForAcceptance.GetLocalizedResource(), peer.Title);

			// Created on the UI thread, so reports come back on it
			var progress = new Progress<TransferProgress>(p =>
			{
				TransferPercent = p.TotalBytes == 0 ? 100 : p.TransferredBytes * 100d / p.TotalBytes;
				StatusText = string.Format(Strings.LanSending.GetLocalizedResource(), p.CurrentFile);
			});

			try
			{
				var result = await Service.SendFilesAsync(peer, FilesToSend, progress, _transferCancellation.Token);
				StatusText = result.Status switch
				{
					TransferStatus.Completed => string.Format(Strings.LanFilesSent.GetLocalizedResource(), result.Files.Count),
					TransferStatus.Rejected => Strings.LanTransferRejected.GetLocalizedResource(),
					TransferStatus.Cancelled => Strings.LanTransferCancelled.GetLocalizedResource(),
					_ => string.Format(Strings.LanSendFailed.GetLocalizedResource(), result.Error),
				};

				if (result.Status == TransferStatus.Completed)
					FilesToSend = [];
			}
			catch (Exception ex)
			{
				StatusText = string.Format(Strings.LanSendFailed.GetLocalizedResource(), ex.Message);
			}
			finally
			{
				_transferCancellation.Dispose();
				_transferCancellation = null;
				IsTransferring = false;
			}
		}

		private static Task OpenReceiveFolderAsync()
		{
			Directory.CreateDirectory(LanNetworkService.ReceiveFolder);
			return NavigationHelpers.OpenPathInNewTab(LanNetworkService.ReceiveFolder, true);
		}
	}
}
