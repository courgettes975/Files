// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Services.InstantSearch;
using Files.App.ViewModels.InstantSearch;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Files.App.Views.InstantSearch
{
	/// <summary>
	/// Content of the NEXUS instant search window.
	/// </summary>
	public sealed partial class InstantSearchPage : Page
	{
		public InstantSearchViewModel ViewModel { get; }

		public FrameworkElement TitleBarElement
			=> WindowTitleBar;

		/// <summary>Handle of the window, for the folder picker.</summary>
		public nint WindowHandle { get; set; }

		public InstantSearchPage()
		{
			ViewModel = new InstantSearchViewModel(Ioc.Default.GetRequiredService<InstantSearchService>());
			InitializeComponent();
			Loaded += (_, _) => FocusQuery();
		}

		public void FocusQuery()
		{
			QueryBox.Focus(FocusState.Programmatic);
			QueryBox.SelectAll();
		}

		private async void QueryBox_KeyDown(object sender, KeyRoutedEventArgs e)
		{
			switch (e.Key)
			{
				case VirtualKey.Enter:
					e.Handled = true;
					if (ViewModel.SearchContent)
						await ViewModel.SearchNowAsync();
					else if (ViewModel.Results.FirstOrDefault() is { } first)
						await ViewModel.OpenAsync(ViewModel.SelectedResult ?? first);
					break;
				case VirtualKey.Down when ViewModel.Results.Count > 0:
					e.Handled = true;
					ResultsList.SelectedIndex = 0;
					(ResultsList.ContainerFromIndex(0) as ListViewItem)?.Focus(FocusState.Keyboard);
					break;
			}
		}

		private async void ResultsList_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
		{
			if ((e.OriginalSource as FrameworkElement)?.DataContext is InstantSearchResult result)
				await ViewModel.OpenAsync(result);
		}

		private async void ResultsList_KeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (e.Key == VirtualKey.Enter && ViewModel.SelectedResult is { } result)
			{
				e.Handled = true;
				await ViewModel.OpenAsync(result);
			}
		}

		private void RemoveRoot_Click(object sender, RoutedEventArgs e)
			=> ViewModel.RemoveRootCommand.Execute((sender as FrameworkElement)?.Tag as string);

		private async void AddRoot_Click(object sender, RoutedEventArgs e)
		{
			var dialogs = Ioc.Default.GetRequiredService<ICommonDialogService>();
			if (dialogs.Open_FileOpenDialog(WindowHandle, true, [], Environment.SpecialFolder.UserProfile, out var folder) && !string.IsNullOrEmpty(folder))
				await ViewModel.AddRootAsync(folder);
		}
	}
}
