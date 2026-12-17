// Copyright (c) NEXUS
// Licensed under the MIT License.

using FluentFTP.Exceptions;
using Files.App.Services.Remote;
using Microsoft.Extensions.Logging;
using Nexus.Cloud.Remote;
using Renci.SshNet.Common;
using System.Collections.ObjectModel;
using System.IO;
using System.Security.Authentication;
using System.Windows.Input;
using Windows.Storage;
using Windows.System;

namespace Files.App.ViewModels.Remote
{
	/// <summary>
	/// View model of the remote connections window: saved FTP, SFTP and WebDAV servers, and the folder being browsed.
	/// </summary>
	public sealed partial class RemoteConnectionsViewModel : ObservableObject
	{
		private static readonly RemoteProtocol[] Protocols = [RemoteProtocol.Ftp, RemoteProtocol.Ftps, RemoteProtocol.Sftp, RemoteProtocol.WebDav, RemoteProtocol.WebDavs];

		private readonly Microsoft.UI.Dispatching.DispatcherQueue _dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
		private readonly IRemoteDialogs _dialogs;
		private IRemoteFileSystem? _fileSystem;
		private CancellationTokenSource? _operation;
		private string? _editId;
		private bool _trustRefused;
		private string _lastDownloadFolder = RemoteConnectionsService.DownloadFolder;

		public RemoteConnectionsViewModel(RemoteConnectionsService service, IRemoteDialogs dialogs)
		{
			Service = service;
			_dialogs = dialogs;

			NewConnectionCommand = new RelayCommand(NewConnection);
			EditConnectionCommand = new RelayCommand(EditConnection);
			SaveConnectionCommand = new RelayCommand(SaveConnection);
			CancelEditCommand = new RelayCommand(() => IsEditing = false);
			DeleteConnectionCommand = new AsyncRelayCommand(DeleteConnectionAsync);
			ConnectCommand = new AsyncRelayCommand(ConnectAsync);
			DisconnectCommand = new AsyncRelayCommand(DisconnectAsync);
			GoUpCommand = new AsyncRelayCommand(GoUpAsync);
			RefreshCommand = new AsyncRelayCommand(() => LoadAsync(CurrentPath));
			DownloadCommand = new AsyncRelayCommand(() => DownloadAsync(RemoteConnectionsService.DownloadFolder));
			DownloadToCommand = new AsyncRelayCommand(DownloadToAsync);
			UploadCommand = new AsyncRelayCommand(() => UploadAsync(FilesToUpload));
			UploadFileCommand = new AsyncRelayCommand(UploadFileAsync);
			NewFolderCommand = new AsyncRelayCommand(NewFolderAsync);
			RenameCommand = new AsyncRelayCommand(RenameAsync);
			DeleteCommand = new AsyncRelayCommand(DeleteAsync);
			CancelCommand = new RelayCommand(() => _operation?.Cancel());
			OpenDownloadFolderCommand = new AsyncRelayCommand(OpenDownloadFolderAsync);
		}

		public RemoteConnectionsService Service { get; }

		public ObservableCollection<RemoteEntryItem> Entries { get; } = [];

		public IReadOnlyList<string> ProtocolNames { get; } = Protocols.Select(RemoteProtocols.DisplayName).ToList();

		private RemoteConnection? _SelectedConnection;
		public RemoteConnection? SelectedConnection
		{
			get => _SelectedConnection;
			set
			{
				if (SetProperty(ref _SelectedConnection, value))
					RefreshState();
			}
		}

		private IReadOnlyList<RemoteEntryItem> _SelectedEntries = [];
		public IReadOnlyList<RemoteEntryItem> SelectedEntries
		{
			get => _SelectedEntries;
			set
			{
				if (SetProperty(ref _SelectedEntries, value))
					RefreshState();
			}
		}

		private IReadOnlyList<string> _FilesToUpload = [];
		/// <summary>Files and folders chosen in the explorer.</summary>
		public IReadOnlyList<string> FilesToUpload
		{
			get => _FilesToUpload;
			set
			{
				if (SetProperty(ref _FilesToUpload, value))
				{
					OnPropertyChanged(nameof(HasFilesToUpload));
					OnPropertyChanged(nameof(FilesToUploadText));
				}
			}
		}

		public bool HasFilesToUpload
			=> FilesToUpload.Count > 0;

		public string FilesToUploadText
			=> FilesToUpload.Count == 1
				? string.Format(Strings.RemoteOneItemToUpload.GetLocalizedResource(), Path.GetFileName(Path.TrimEndingDirectorySeparator(FilesToUpload[0])))
				: string.Format(Strings.RemoteItemsToUpload.GetLocalizedResource(), FilesToUpload.Count);

		private string _CurrentPath = RemotePath.Root;
		public string CurrentPath
		{
			get => _CurrentPath;
			private set => SetProperty(ref _CurrentPath, value);
		}

		private string _StatusText = string.Empty;
		public string StatusText
		{
			get => _StatusText;
			private set => SetProperty(ref _StatusText, value);
		}

		private double _ProgressPercent;
		public double ProgressPercent
		{
			get => _ProgressPercent;
			private set => SetProperty(ref _ProgressPercent, value);
		}

		private bool _IsBusy;
		public bool IsBusy
		{
			get => _IsBusy;
			private set
			{
				if (SetProperty(ref _IsBusy, value))
					RefreshState();
			}
		}

		private bool _IsEditing;
		public bool IsEditing
		{
			get => _IsEditing;
			set
			{
				if (SetProperty(ref _IsEditing, value))
					RefreshState();
			}
		}

		public bool IsConnected
			=> _fileSystem is not null;

		public bool ShowBrowser
			=> IsConnected && !IsEditing;

		public bool ShowWelcome
			=> !IsConnected && !IsEditing;

		public bool CanConnect
			=> SelectedConnection is not null && !IsConnected && !IsBusy && !IsEditing;

		public bool CanChangeConnection
			=> SelectedConnection is not null && !IsConnected && !IsBusy;

		public bool CanBrowse
			=> IsConnected && !IsBusy;

		public bool CanGoUp
			=> CanBrowse && RemotePath.GetParent(CurrentPath) is not null;

		public bool HasSelection
			=> CanBrowse && SelectedEntries.Count > 0;

		public bool HasSingleSelection
			=> CanBrowse && SelectedEntries.Count == 1;

		public bool CanUpload
			=> CanBrowse && HasFilesToUpload;

		public string ConnectedTitle
			=> _fileSystem?.Connection.Title ?? string.Empty;

		// Connection editor

		private string _EditName = string.Empty;
		public string EditName { get => _EditName; set => SetProperty(ref _EditName, value); }

		private int _EditProtocolIndex = 2;
		public int EditProtocolIndex
		{
			get => _EditProtocolIndex;
			set
			{
				if (SetProperty(ref _EditProtocolIndex, value))
				{
					OnPropertyChanged(nameof(EditPortPlaceholder));
					OnPropertyChanged(nameof(IsUnencrypted));
				}
			}
		}

		private string _EditHost = string.Empty;
		public string EditHost { get => _EditHost; set => SetProperty(ref _EditHost, value); }

		private string _EditPort = string.Empty;
		public string EditPort { get => _EditPort; set => SetProperty(ref _EditPort, value); }

		private string _EditUserName = string.Empty;
		public string EditUserName { get => _EditUserName; set => SetProperty(ref _EditUserName, value); }

		private string _EditPassword = string.Empty;
		public string EditPassword { get => _EditPassword; set => SetProperty(ref _EditPassword, value); }

		private string _EditStartPath = RemotePath.Root;
		public string EditStartPath { get => _EditStartPath; set => SetProperty(ref _EditStartPath, value); }

		private string _EditError = string.Empty;
		public string EditError { get => _EditError; private set => SetProperty(ref _EditError, value); }

		public string EditPortPlaceholder
			=> RemoteProtocols.DefaultPort(SelectedProtocol).ToString();

		public bool IsUnencrypted
			=> RemoteProtocols.IsUnencrypted(SelectedProtocol);

		private RemoteProtocol SelectedProtocol
			=> Protocols[Math.Clamp(EditProtocolIndex, 0, Protocols.Length - 1)];

		public ICommand NewConnectionCommand { get; }
		public ICommand EditConnectionCommand { get; }
		public ICommand SaveConnectionCommand { get; }
		public ICommand CancelEditCommand { get; }
		public ICommand DeleteConnectionCommand { get; }
		public ICommand ConnectCommand { get; }
		public ICommand DisconnectCommand { get; }
		public ICommand GoUpCommand { get; }
		public ICommand RefreshCommand { get; }
		public ICommand DownloadCommand { get; }
		public ICommand DownloadToCommand { get; }
		public ICommand UploadCommand { get; }
		public ICommand UploadFileCommand { get; }
		public ICommand NewFolderCommand { get; }
		public ICommand RenameCommand { get; }
		public ICommand DeleteCommand { get; }
		public ICommand CancelCommand { get; }
		public ICommand OpenDownloadFolderCommand { get; }

		/// <summary>Opens a folder, or downloads a file to a temporary folder and opens it.</summary>
		public async Task OpenAsync(RemoteEntryItem item)
		{
			if (!CanBrowse)
				return;

			if (item.Entry.IsDirectory)
			{
				await LoadAsync(item.Entry.Path);
				return;
			}

			var folder = Path.Combine(Path.GetTempPath(), "NEXUS", "Remote", Guid.NewGuid().ToString("N"));
			var created = await RunTransferAsync((fileSystem, progress, token) => RemoteTransfer.DownloadAsync(fileSystem, [item.Entry], folder, progress, token));
			if (created is { Count: 1 })
			{
				var file = await StorageFile.GetFileFromPathAsync(created[0]);
				await Launcher.LaunchFileAsync(file);
				StatusText = string.Empty;
			}
		}

		/// <summary>Uploads files dropped on the window.</summary>
		public Task UploadAsync(IReadOnlyList<string> paths)
			=> paths.Count == 0 || !CanBrowse
				? Task.CompletedTask
				: UploadCoreAsync(paths);

		public async Task CloseAsync()
		{
			_operation?.Cancel();
			await DisconnectAsync();
		}

		private void NewConnection()
		{
			_editId = null;
			EditName = string.Empty;
			EditProtocolIndex = 2;
			EditHost = string.Empty;
			EditPort = string.Empty;
			EditUserName = string.Empty;
			EditPassword = string.Empty;
			EditStartPath = RemotePath.Root;
			EditError = string.Empty;
			IsEditing = true;
		}

		private void EditConnection()
		{
			if (SelectedConnection is not { } connection)
				return;

			_editId = connection.Id;
			EditName = connection.Name;
			EditProtocolIndex = Array.IndexOf(Protocols, connection.Protocol);
			EditHost = connection.Host;
			EditPort = connection.Port > 0 ? connection.Port.ToString() : string.Empty;
			EditUserName = connection.UserName;
			EditPassword = Service.GetPassword(connection.Id) ?? string.Empty;
			EditStartPath = connection.StartPath;
			EditError = string.Empty;
			IsEditing = true;
		}

		private void SaveConnection()
		{
			var host = EditHost.Trim();
			var port = 0;
			if (string.IsNullOrEmpty(host) || host.Contains(' ') || host.Contains('/'))
			{
				EditError = Strings.RemoteInvalidHost.GetLocalizedResource();
				return;
			}

			if (!string.IsNullOrWhiteSpace(EditPort) && (!int.TryParse(EditPort.Trim(), out port) || port is < 1 or > 65535))
			{
				EditError = Strings.RemoteInvalidPort.GetLocalizedResource();
				return;
			}

			var existing = Service.Connections.FirstOrDefault(c => c.Id == _editId);
			var connection = (existing ?? new RemoteConnection()) with
			{
				Name = EditName.Trim(),
				Protocol = SelectedProtocol,
				Host = host,
				Port = port,
				UserName = EditUserName.Trim(),
				StartPath = RemotePath.Normalize(EditStartPath),
			};

			// A new address means a new server key.
			if (existing is not null && (existing.Host != connection.Host || existing.EffectivePort != connection.EffectivePort || existing.Protocol != connection.Protocol))
				connection = connection with { TrustedFingerprint = null };

			Service.Save(connection, EditPassword);
			IsEditing = false;
			SelectedConnection = Service.Connections.FirstOrDefault(c => c.Id == connection.Id);
		}

		private async Task DeleteConnectionAsync()
		{
			if (SelectedConnection is not { } connection)
				return;

			if (!await _dialogs.ConfirmDeleteAsync(string.Format(Strings.RemoteDeleteConnectionConfirm.GetLocalizedResource(), connection.Title)))
				return;

			Service.Delete(connection);
			IsEditing = false;
			SelectedConnection = null;
		}

		private async Task ConnectAsync()
		{
			if (SelectedConnection is not { } connection || IsConnected)
				return;

			IsBusy = true;
			_trustRefused = false;
			_operation = new CancellationTokenSource(TimeSpan.FromSeconds(60));
			OnPropertyChanged(nameof(IsTransferring));
			StatusText = string.Format(Strings.RemoteConnecting.GetLocalizedResource(), connection.Title);
			try
			{
				_fileSystem = await Service.ConnectAsync(connection, AskTrust, _operation.Token);
				OnPropertyChanged(nameof(ConnectedTitle));
				IsBusy = false;
				await LoadAsync(connection.StartPath);
			}
			catch (Exception ex)
			{
				StatusText = DescribeError(ex);
			}
			finally
			{
				_operation.Dispose();
				_operation = null;
				IsBusy = false;
				RefreshState();
			}
		}

		private async Task DisconnectAsync()
		{
			if (_fileSystem is not { } fileSystem)
				return;

			_fileSystem = null;
			Entries.Clear();
			SelectedEntries = [];
			StatusText = string.Empty;
			RefreshState();
			await SafetyExtensions.IgnoreExceptions(() => fileSystem.DisposeAsync().AsTask(), App.Logger);
		}

		private Task GoUpAsync()
			=> RemotePath.GetParent(CurrentPath) is { } parent ? LoadAsync(parent) : Task.CompletedTask;

		private async Task LoadAsync(string path)
		{
			if (_fileSystem is not { } fileSystem)
				return;

			IsBusy = true;
			try
			{
				var entries = await Task.Run(() => fileSystem.ListAsync(path));
				CurrentPath = RemotePath.Normalize(path);
				Entries.Clear();
				foreach (var entry in entries)
					Entries.Add(new RemoteEntryItem(entry));

				SelectedEntries = [];
				StatusText = string.Format(Strings.RemoteItemCount.GetLocalizedResource(), entries.Count);
			}
			catch (Exception ex)
			{
				StatusText = DescribeError(ex);
			}
			finally
			{
				IsBusy = false;
			}
		}

		private async Task DownloadToAsync()
		{
			if (_dialogs.PickPath(folder: true) is { } folder)
				await DownloadAsync(folder);
		}

		private async Task DownloadAsync(string folder)
		{
			var entries = SelectedEntries.Select(item => item.Entry).ToList();
			if (entries.Count == 0)
				return;

			var created = await RunTransferAsync((fileSystem, progress, token) => RemoteTransfer.DownloadAsync(fileSystem, entries, folder, progress, token));
			if (created is not null)
			{
				_lastDownloadFolder = folder;
				StatusText = string.Format(Strings.RemoteDownloaded.GetLocalizedResource(), created.Count, folder);
			}
		}

		private async Task UploadFileAsync()
		{
			if (_dialogs.PickPath(folder: false) is { } file)
				await UploadAsync([file]);
		}

		private async Task UploadCoreAsync(IReadOnlyList<string> paths)
		{
			var folder = CurrentPath;
			var created = await RunTransferAsync((fileSystem, progress, token) => RemoteTransfer.UploadAsync(fileSystem, paths, folder, progress, token));
			if (created is null)
				return;

			if (ReferenceEquals(paths, FilesToUpload))
				FilesToUpload = [];

			await LoadAsync(folder);
			StatusText = string.Format(Strings.RemoteUploaded.GetLocalizedResource(), created.Count);
		}

		private async Task NewFolderAsync()
		{
			if (_fileSystem is not { } fileSystem)
				return;

			var name = await _dialogs.AskNameAsync(Strings.RemoteNewFolder.GetLocalizedResource(), Strings.RemoteNewFolderName.GetLocalizedResource());
			if (!RemotePath.IsValidName(name))
				return;

			await RunAsync(() => fileSystem.CreateDirectoryAsync(RemotePath.Combine(CurrentPath, name!.Trim())));
		}

		private async Task RenameAsync()
		{
			if (_fileSystem is not { } fileSystem || SelectedEntries is not [var item])
				return;

			var name = await _dialogs.AskNameAsync(Strings.Rename.GetLocalizedResource(), item.Name);
			if (!RemotePath.IsValidName(name) || name == item.Name)
				return;

			await RunAsync(() => fileSystem.RenameAsync(item.Entry.Path, RemotePath.Combine(CurrentPath, name!.Trim())));
		}

		private async Task DeleteAsync()
		{
			if (_fileSystem is not { } fileSystem || SelectedEntries.Count == 0)
				return;

			var entries = SelectedEntries.Select(item => item.Entry).ToList();
			var message = entries.Count == 1
				? string.Format(Strings.RemoteDeleteOneConfirm.GetLocalizedResource(), entries[0].Name)
				: string.Format(Strings.RemoteDeleteManyConfirm.GetLocalizedResource(), entries.Count);
			if (!await _dialogs.ConfirmDeleteAsync(message))
				return;

			await RunAsync(async () =>
			{
				foreach (var entry in entries)
					await fileSystem.DeleteAsync(entry);
			});
		}

		/// <summary>Runs a change on the server, then lists the folder again.</summary>
		private async Task RunAsync(Func<Task> action)
		{
			IsBusy = true;
			try
			{
				await Task.Run(action);
			}
			catch (Exception ex)
			{
				IsBusy = false;
				StatusText = DescribeError(ex);
				return;
			}

			IsBusy = false;
			await LoadAsync(CurrentPath);
		}

		private async Task<IReadOnlyList<string>?> RunTransferAsync(
			Func<IRemoteFileSystem, IProgress<RemoteTransferProgress>, CancellationToken, Task<IReadOnlyList<string>>> transfer)
		{
			if (_fileSystem is not { } fileSystem)
				return null;

			IsBusy = true;
			ProgressPercent = 0;
			_operation = new CancellationTokenSource();
			OnPropertyChanged(nameof(IsTransferring));

			// Created on the UI thread, so that reports come back to it.
			var progress = CreateProgress();
			var token = _operation.Token;
			try
			{
				return await Task.Run(() => transfer(fileSystem, progress, token));
			}
			catch (OperationCanceledException)
			{
				StatusText = Strings.RemoteCancelled.GetLocalizedResource();
				return null;
			}
			catch (Exception ex)
			{
				StatusText = DescribeError(ex);
				return null;
			}
			finally
			{
				_operation.Dispose();
				_operation = null;
				IsBusy = false;
				OnPropertyChanged(nameof(IsTransferring));
			}
		}

		/// <summary>True while a connection or a copy can be cancelled.</summary>
		public bool IsTransferring
			=> _operation is not null;

		private Progress<RemoteTransferProgress> CreateProgress()
			=> new(progress =>
			{
				ProgressPercent = progress.Percent;
				StatusText = string.Format(Strings.RemoteTransferring.GetLocalizedResource(), progress.CurrentName, Math.Min(progress.FilesDone + 1, progress.FilesTotal), progress.FilesTotal);
			});

		private Task OpenDownloadFolderAsync()
		{
			Directory.CreateDirectory(_lastDownloadFolder);
			return NavigationHelpers.OpenPathInNewTab(_lastDownloadFolder, true);
		}

		/// <summary>Called on a background thread while connecting; waits for the user's answer.</summary>
		private bool AskTrust(RemoteTrustRequest request)
		{
			// Never wait on the UI thread for a dialog it must show.
			if (_dispatcher.HasThreadAccess)
				return false;

			var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
			var queued = _dispatcher.TryEnqueue(async () =>
			{
				try
				{
					answer.TrySetResult(await _dialogs.ConfirmTrustAsync(request));
				}
				catch (Exception ex)
				{
					App.Logger.LogWarning(ex, "Remote trust dialog failed");
					answer.TrySetResult(false);
				}
			});

			var trusted = queued && answer.Task.GetAwaiter().GetResult();
			_trustRefused |= !trusted;
			return trusted;
		}

		private string DescribeError(Exception ex)
		{
			if (_trustRefused)
				return Strings.RemoteServerNotTrusted.GetLocalizedResource();

			App.Logger.LogInformation(ex, "Remote connection error");
			return ex switch
			{
				UnauthorizedAccessException or SshAuthenticationException or FtpAuthenticationException
					=> Strings.RemoteLoginRefused.GetLocalizedResource(),
				OperationCanceledException or TimeoutException or SshOperationTimeoutException
					=> Strings.RemoteTimeout.GetLocalizedResource(),
				AuthenticationException
					=> Strings.RemoteServerNotTrusted.GetLocalizedResource(),
				_ => string.Format(Strings.RemoteError.GetLocalizedResource(), (ex.InnerException ?? ex).Message),
			};
		}

		private void RefreshState()
		{
			OnPropertyChanged(nameof(IsConnected));
			OnPropertyChanged(nameof(ShowBrowser));
			OnPropertyChanged(nameof(ShowWelcome));
			OnPropertyChanged(nameof(CanConnect));
			OnPropertyChanged(nameof(CanChangeConnection));
			OnPropertyChanged(nameof(CanBrowse));
			OnPropertyChanged(nameof(CanGoUp));
			OnPropertyChanged(nameof(HasSelection));
			OnPropertyChanged(nameof(HasSingleSelection));
			OnPropertyChanged(nameof(CanUpload));
			OnPropertyChanged(nameof(IsTransferring));
		}
	}
}
