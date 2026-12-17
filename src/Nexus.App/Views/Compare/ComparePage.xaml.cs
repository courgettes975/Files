// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.ViewModels.Compare;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Files.App.Views.Compare
{
	/// <summary>
	/// Content of the NEXUS compare window.
	/// </summary>
	public sealed partial class ComparePage : Page
	{
		public CompareViewModel ViewModel { get; } = new();

		public FrameworkElement TitleBarElement
			=> WindowTitleBar;

		/// <summary>Handle of the window, for the file and folder pickers.</summary>
		public nint WindowHandle { get; set; }

		public ComparePage()
		{
			InitializeComponent();
		}

		private async void Compare_Click(object sender, RoutedEventArgs e)
			=> await ViewModel.RefreshAsync();

		private async void Swap_Click(object sender, RoutedEventArgs e)
			=> await ViewModel.SwapAsync();

		private async void Back_Click(object sender, RoutedEventArgs e)
			=> await ViewModel.GoBackAsync();

		private async void Path_KeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (e.Key == VirtualKey.Enter)
			{
				e.Handled = true;
				await ViewModel.RefreshAsync();
			}
		}

		private async void Entries_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
		{
			if ((e.OriginalSource as FrameworkElement)?.DataContext is CompareEntryItem item)
				await ViewModel.OpenEntryAsync(item);
		}

		private void Browse_Click(object sender, RoutedEventArgs e)
		{
			var tag = (sender as FrameworkElement)?.Tag as string ?? string.Empty;
			var dialogs = Ioc.Default.GetRequiredService<ICommonDialogService>();
			if (!dialogs.Open_FileOpenDialog(WindowHandle, tag.EndsWith("Folder", StringComparison.Ordinal), [], Environment.SpecialFolder.UserProfile, out var path) || string.IsNullOrEmpty(path))
				return;

			if (tag.StartsWith("Left", StringComparison.Ordinal))
				ViewModel.LeftPath = path;
			else
				ViewModel.RightPath = path;
		}
	}
}
