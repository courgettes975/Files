// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.ViewModels.Notes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Files.App.Views.Notes
{
	/// <summary>
	/// Content of the NEXUS "Tags and notes" window.
	/// </summary>
	public sealed partial class TagsNotesPage : Page
	{
		public TagsNotesViewModel ViewModel { get; } = new();

		public FrameworkElement TitleBarElement
			=> WindowTitleBar;

		public TagsNotesPage()
		{
			InitializeComponent();
		}

		/// <summary>Opens the folder of the item in a new tab of the main window.</summary>
		private async void Items_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
		{
			if ((e.OriginalSource as FrameworkElement)?.DataContext is not OrganizedItemView item)
				return;

			var folder = SystemIO.Directory.Exists(item.Path) ? item.Path : item.Folder;
			if (folder.Length > 0)
			{
				await NavigationHelpers.OpenPathInNewTab(folder, true);
				MainWindow.Instance.Activate();
			}
		}
	}
}
