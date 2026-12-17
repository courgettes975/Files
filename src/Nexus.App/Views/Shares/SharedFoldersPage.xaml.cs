// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Services.Network;
using Files.App.ViewModels.Shares;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using System.IO;

namespace Files.App.Views.Shares
{
	/// <summary>
	/// Content of the shared folders window.
	/// </summary>
	public sealed partial class SharedFoldersPage : Page
	{
		public SharedFoldersViewModel ViewModel { get; }

		public FrameworkElement TitleBarElement
			=> WindowTitleBar;

		/// <summary>Handle of the window, for the folder picker.</summary>
		public nint WindowHandle { get; set; }

		public SharedFoldersPage()
		{
			ViewModel = new SharedFoldersViewModel(Ioc.Default.GetRequiredService<LanNetworkService>());
			InitializeComponent();
		}

		/// <summary>Shares a folder and shows the list of shared folders.</summary>
		public void Share(string folder)
		{
			ViewModel.AddShare(folder);
			Tabs.SelectedIndex = 0;
		}

		private static T? ItemOf<T>(object sender)
			where T : class
			=> (sender as FrameworkElement)?.DataContext as T;

		private void AddShare_Click(object sender, RoutedEventArgs e)
		{
			if (PickFolder() is { } folder)
				ViewModel.AddShare(folder);
		}

		private void RemoveShare_Click(object sender, RoutedEventArgs e)
		{
			if (ItemOf<SharedFolderItem>(sender) is { } item)
				ViewModel.RemoveShare(item);
		}

		private void RefreshPeers_Click(object sender, RoutedEventArgs e)
			=> ViewModel.RefreshPeers();

		private async void Up_Click(object sender, RoutedEventArgs e)
			=> await ViewModel.UpAsync();

		private async void EntriesList_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
		{
			if ((e.OriginalSource as FrameworkElement)?.DataContext is RemoteEntryItem item)
				await ViewModel.OpenAsync(item);
		}

		private async void Download_Click(object sender, RoutedEventArgs e)
		{
			var items = EntriesList.SelectedItems.OfType<RemoteEntryItem>().ToList();
			if (items.Count == 0)
			{
				ViewModel.Status = Strings.SharesSelectFirst.GetLocalizedResource();
				return;
			}

			await ViewModel.DownloadAsync(items, LanNetworkService.ReceiveFolder);
		}

		private async void Subscribe_Click(object sender, RoutedEventArgs e)
		{
			if (PickFolder() is { } folder)
				await ViewModel.SubscribeAsync(folder);
		}

		private async void SyncNow_Click(object sender, RoutedEventArgs e)
		{
			if (ItemOf<SubscriptionItem>(sender) is { } item)
				await ViewModel.SyncAsync(item.Subscription);
		}

		private void AutoSync_Click(object sender, RoutedEventArgs e)
		{
			if (ItemOf<SubscriptionItem>(sender) is { } item)
				ViewModel.ToggleAutoSync(item);
		}

		private async void OpenLocal_Click(object sender, RoutedEventArgs e)
		{
			if (ItemOf<SubscriptionItem>(sender) is { } item && Directory.Exists(item.Folder))
				await NavigationHelpers.OpenPathInNewTab(item.Folder, true);
		}

		private void RemoveSubscription_Click(object sender, RoutedEventArgs e)
		{
			if (ItemOf<SubscriptionItem>(sender) is { } item)
				ViewModel.RemoveSubscription(item);
		}

		private void Cancel_Click(object sender, RoutedEventArgs e)
			=> ViewModel.Cancel();

		private string? PickFolder()
		{
			var dialogs = Ioc.Default.GetRequiredService<ICommonDialogService>();
			return dialogs.Open_FileOpenDialog(WindowHandle, true, [], Environment.SpecialFolder.UserProfile, out var folder) && !string.IsNullOrEmpty(folder) ? folder : null;
		}
	}
}
