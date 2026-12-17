// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Services.History;
using Files.App.ViewModels.History;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Files.App.Views.History
{
	/// <summary>
	/// Content of the NEXUS history window.
	/// </summary>
	public sealed partial class HistoryPage : Page
	{
		public HistoryViewModel ViewModel { get; }

		public FrameworkElement TitleBarElement
			=> WindowTitleBar;

		public HistoryPage()
		{
			ViewModel = new HistoryViewModel(Ioc.Default.GetRequiredService<OperationHistoryService>());
			InitializeComponent();
		}

		private static T? ItemOf<T>(object sender) where T : class
			=> (sender as FrameworkElement)?.DataContext as T;

		private async void Undo_Click(object sender, RoutedEventArgs e)
		{
			if (ItemOf<HistoryEntryItem>(sender) is { } item)
				await ViewModel.UndoAsync(item);
		}

		private async void OpenLocation_Click(object sender, RoutedEventArgs e)
		{
			if (ItemOf<HistoryEntryItem>(sender) is { } item)
				await ViewModel.OpenLocationAsync(item);
		}

		private void ClearJournal_Click(object sender, RoutedEventArgs e)
		{
			ClearFlyout.Hide();
			ViewModel.ClearJournal();
		}

		private async void OpenFileFolder_Click(object sender, RoutedEventArgs e)
		{
			if (ItemOf<VersionedFileItem>(sender) is { } item)
				await ViewModel.OpenFileFolderAsync(item);
		}

		private async void OpenVersion_Click(object sender, RoutedEventArgs e)
		{
			if (ItemOf<FileVersionItem>(sender) is { } item)
				await ViewModel.OpenVersionAsync(item);
		}

		private async void RestoreVersion_Click(object sender, RoutedEventArgs e)
		{
			if (ItemOf<FileVersionItem>(sender) is { } item)
				await ViewModel.RestoreAsync(item);
		}

		private async void DeleteVersion_Click(object sender, RoutedEventArgs e)
		{
			if (ItemOf<FileVersionItem>(sender) is { } item)
				await ViewModel.DeleteVersionAsync(item);
		}

		/// <summary>Shows the versions tab, for example after saving one.</summary>
		public async void ShowVersions()
		{
			await ViewModel.RefreshVersionsAsync();
			if (Content is Grid grid && grid.Children.OfType<Pivot>().FirstOrDefault() is { } pivot)
				pivot.SelectedIndex = 1;
		}
	}
}
