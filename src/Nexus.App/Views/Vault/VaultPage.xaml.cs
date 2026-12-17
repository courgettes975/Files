// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.ViewModels.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace Files.App.Views.Vault
{
	/// <summary>
	/// Content of the NEXUS encrypted vault window.
	/// </summary>
	public sealed partial class VaultPage : Page
	{
		public VaultViewModel ViewModel { get; } = new();

		public FrameworkElement TitleBarElement
			=> WindowTitleBar;

		/// <summary>Handle of the window, for the file and folder pickers.</summary>
		public nint WindowHandle { get; set; }

		public VaultPage()
		{
			InitializeComponent();
			PointerMoved += (_, _) => ViewModel.Touch();
			KeyDown += (_, _) => ViewModel.Touch();
		}

		private IReadOnlyList<VaultEntryItem> SelectedEntries
			=> EntriesList.SelectedItems.OfType<VaultEntryItem>().ToList();

		private void BrowseVault_Click(object sender, RoutedEventArgs e)
		{
			if (Pick(true) is { } folder)
				ViewModel.VaultFolder = folder;
		}

		private async void Unlock_Click(object sender, RoutedEventArgs e)
			=> await UnlockAsync();

		private async void Password_KeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (e.Key == VirtualKey.Enter)
			{
				e.Handled = true;
				await UnlockAsync();
			}
		}

		private async Task UnlockAsync()
		{
			if (await ViewModel.UnlockOrCreateAsync(PasswordInput.Password, ConfirmInput.Password))
			{
				PasswordInput.Password = string.Empty;
				ConfirmInput.Password = string.Empty;
			}
		}

		private async void AddFile_Click(object sender, RoutedEventArgs e)
		{
			if (Pick(false) is { } file)
				await ViewModel.AddAsync([file], string.Empty);
		}

		private async void AddFolder_Click(object sender, RoutedEventArgs e)
		{
			if (Pick(true) is { } folder)
				await ViewModel.AddAsync([folder], string.Empty);
		}

		private async void Open_Click(object sender, RoutedEventArgs e)
		{
			if (SelectedEntries.FirstOrDefault() is { } item)
				await ViewModel.OpenAsync(item);
		}

		private async void EntriesList_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
		{
			if ((e.OriginalSource as FrameworkElement)?.DataContext is VaultEntryItem item)
				await ViewModel.OpenAsync(item);
		}

		private async void Extract_Click(object sender, RoutedEventArgs e)
		{
			var items = SelectedEntries;
			if (items.Count > 0 && Pick(true) is { } folder)
				await ViewModel.ExtractAsync(items, folder);
		}

		private void RenameFlyout_Opening(object sender, object e)
			=> RenameInput.Text = SelectedEntries.FirstOrDefault()?.Name ?? string.Empty;

		private void Rename_Click(object sender, RoutedEventArgs e)
		{
			RenameFlyout.Hide();
			if (SelectedEntries.FirstOrDefault() is { } item)
				ViewModel.Rename(item, RenameInput.Text);
		}

		private void Remove_Click(object sender, RoutedEventArgs e)
		{
			RemoveFlyout.Hide();
			ViewModel.Remove(SelectedEntries);
		}

		private async void ChangePassword_Click(object sender, RoutedEventArgs e)
		{
			PasswordFlyout.Hide();
			await ViewModel.ChangePasswordAsync(CurrentPasswordInput.Password, NewPasswordInput.Password, NewConfirmInput.Password);
			CurrentPasswordInput.Password = string.Empty;
			NewPasswordInput.Password = string.Empty;
			NewConfirmInput.Password = string.Empty;
		}

		private void Lock_Click(object sender, RoutedEventArgs e)
			=> ViewModel.Lock();

		private void EntriesList_DragOver(object sender, DragEventArgs e)
		{
			if (ViewModel.IsUnlocked && e.DataView.Contains(StandardDataFormats.StorageItems))
			{
				e.AcceptedOperation = DataPackageOperation.Copy;
				e.DragUIOverride.Caption = Strings.VaultDropHint.GetLocalizedResource();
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

			await ViewModel.AddAsync(paths, string.Empty);
		}

		private string? Pick(bool folder)
		{
			var dialogs = Ioc.Default.GetRequiredService<ICommonDialogService>();
			return dialogs.Open_FileOpenDialog(WindowHandle, folder, [], Environment.SpecialFolder.UserProfile, out var path) && !string.IsNullOrEmpty(path) ? path : null;
		}
	}
}
