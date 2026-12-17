// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.ViewModels.Sync;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Files.App.Views.Sync
{
	/// <summary>
	/// Content of the NEXUS folder synchronisation window.
	/// </summary>
	public sealed partial class FolderSyncPage : Page
	{
		public FolderSyncViewModel ViewModel { get; } = new();

		public FrameworkElement TitleBarElement
			=> WindowTitleBar;

		/// <summary>Handle of the window, for the folder picker.</summary>
		public nint WindowHandle { get; set; }

		public FolderSyncPage()
		{
			InitializeComponent();
		}

		private void New_Click(object sender, RoutedEventArgs e)
			=> ViewModel.New();

		private void Save_Click(object sender, RoutedEventArgs e)
			=> ViewModel.Save();

		private async void Preview_Click(object sender, RoutedEventArgs e)
			=> await ViewModel.PreviewAsync();

		private async void Run_Click(object sender, RoutedEventArgs e)
			=> await ViewModel.RunAsync();

		private void Cancel_Click(object sender, RoutedEventArgs e)
			=> ViewModel.Cancel();

		private void Delete_Click(object sender, RoutedEventArgs e)
		{
			DeleteFlyout.Hide();
			ViewModel.Delete();
		}

		private void BrowseLeft_Click(object sender, RoutedEventArgs e)
		{
			if (PickFolder() is { } folder)
				ViewModel.Left = folder;
		}

		private void BrowseRight_Click(object sender, RoutedEventArgs e)
		{
			if (PickFolder() is { } folder)
				ViewModel.Right = folder;
		}

		private string? PickFolder()
		{
			var dialogs = Ioc.Default.GetRequiredService<ICommonDialogService>();
			return dialogs.Open_FileOpenDialog(WindowHandle, true, [], Environment.SpecialFolder.UserProfile, out var path) && !string.IsNullOrEmpty(path) ? path : null;
		}
	}
}
