// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Services.Remote;
using Files.App.ViewModels.Remote;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Nexus.Cloud.Remote;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace Files.App.Views.Remote
{
	/// <summary>
	/// Content of the NEXUS remote connections window (FTP, SFTP, WebDAV).
	/// </summary>
	public sealed partial class RemoteConnectionsPage : Page, IRemoteDialogs
	{
		public RemoteConnectionsViewModel ViewModel { get; }

		public FrameworkElement TitleBarElement
			=> WindowTitleBar;

		/// <summary>Handle of the window, for the file pickers.</summary>
		public nint WindowHandle { get; set; }

		public RemoteConnectionsPage()
		{
			ViewModel = new RemoteConnectionsViewModel(Ioc.Default.GetRequiredService<RemoteConnectionsService>(), this);
			InitializeComponent();
		}

		public async Task<bool> ConfirmTrustAsync(RemoteTrustRequest request)
		{
			// Resource values stay on one line; the line breaks are added here.
			var message = request.HasChanged
				? string.Join(Environment.NewLine,
					string.Format(Strings.RemoteTrustChangedMessage.GetLocalizedResource(), request.Host),
					string.Format(Strings.RemoteTrustPrevious.GetLocalizedResource(), request.PreviousFingerprint),
					string.Format(Strings.RemoteTrustNew.GetLocalizedResource(), request.Fingerprint))
				: string.Join(Environment.NewLine,
					string.Format(Strings.RemoteTrustMessage.GetLocalizedResource(), request.Host),
					request.Fingerprint);

			var dialog = CreateDialog(Strings.RemoteTrustTitle.GetLocalizedResource(), Strings.RemoteTrust.GetLocalizedResource());
			dialog.Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
			return await dialog.ShowAsync() == ContentDialogResult.Primary;
		}

		public async Task<bool> ConfirmDeleteAsync(string message)
		{
			var dialog = CreateDialog(Strings.Delete.GetLocalizedResource(), Strings.Delete.GetLocalizedResource());
			dialog.Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap };
			return await dialog.ShowAsync() == ContentDialogResult.Primary;
		}

		public async Task<string?> AskNameAsync(string title, string initialName)
		{
			var box = new TextBox { Text = initialName };
			box.Loaded += (_, _) =>
			{
				box.Focus(FocusState.Programmatic);
				box.SelectAll();
			};

			var dialog = CreateDialog(title, Strings.OK.GetLocalizedResource());
			dialog.Content = box;
			return await dialog.ShowAsync() == ContentDialogResult.Primary ? box.Text : null;
		}

		public string? PickPath(bool folder)
		{
			var dialogs = Ioc.Default.GetRequiredService<ICommonDialogService>();
			return dialogs.Open_FileOpenDialog(WindowHandle, folder, [], Environment.SpecialFolder.Desktop, out var path) && !string.IsNullOrEmpty(path)
				? path
				: null;
		}

		private ContentDialog CreateDialog(string title, string primaryText)
			=> new()
			{
				Title = title,
				PrimaryButtonText = primaryText,
				CloseButtonText = Strings.Cancel.GetLocalizedResource(),
				DefaultButton = ContentDialogButton.Close,
				XamlRoot = XamlRoot,
				RequestedTheme = ActualTheme,
			};

		private void EntriesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
			=> ViewModel.SelectedEntries = EntriesList.SelectedItems.OfType<RemoteEntryItem>().ToList();

		private async void EntriesList_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
		{
			if ((e.OriginalSource as FrameworkElement)?.DataContext is RemoteEntryItem item)
				await ViewModel.OpenAsync(item);
		}

		private async void EntriesList_KeyDown(object sender, KeyRoutedEventArgs e)
		{
			switch (e.Key)
			{
				case VirtualKey.Enter when ViewModel.SelectedEntries is [var item]:
					e.Handled = true;
					await ViewModel.OpenAsync(item);
					break;
				case VirtualKey.Back when ViewModel.CanGoUp:
					e.Handled = true;
					ViewModel.GoUpCommand.Execute(null);
					break;
				case VirtualKey.Delete when ViewModel.HasSelection:
					e.Handled = true;
					ViewModel.DeleteCommand.Execute(null);
					break;
				case VirtualKey.F2 when ViewModel.HasSingleSelection:
					e.Handled = true;
					ViewModel.RenameCommand.Execute(null);
					break;
			}
		}

		private void EntriesList_DragOver(object sender, DragEventArgs e)
		{
			if (ViewModel.CanBrowse && e.DataView.Contains(StandardDataFormats.StorageItems))
			{
				e.AcceptedOperation = DataPackageOperation.Copy;
				e.DragUIOverride.Caption = Strings.RemoteDropHint.GetLocalizedResource();
			}
		}

		private async void EntriesList_Drop(object sender, DragEventArgs e)
		{
			if (!e.DataView.Contains(StandardDataFormats.StorageItems))
				return;

			var deferral = e.GetDeferral();
			IReadOnlyList<string> paths;
			try
			{
				var items = await e.DataView.GetStorageItemsAsync();
				paths = items.Select(item => item.Path).Where(path => !string.IsNullOrEmpty(path)).ToList();
			}
			finally
			{
				deferral.Complete();
			}

			await ViewModel.UploadAsync(paths);
		}
	}
}
