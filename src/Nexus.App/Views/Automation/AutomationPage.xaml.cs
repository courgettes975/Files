// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Services.Automation;
using Files.App.ViewModels.Automation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Files.App.Views.Automation
{
	/// <summary>
	/// Content of the NEXUS automations window.
	/// </summary>
	public sealed partial class AutomationPage : Page
	{
		public AutomationViewModel ViewModel { get; }

		public FrameworkElement TitleBarElement
			=> WindowTitleBar;

		/// <summary>Handle of the window, for the folder picker.</summary>
		public nint WindowHandle { get; set; }

		public AutomationPage()
		{
			ViewModel = new AutomationViewModel(Ioc.Default.GetRequiredService<AutomationService>());
			InitializeComponent();
			if (ViewModel.Rules.Count == 0)
				ViewModel.New();
		}

		/// <summary>Starts a new rule on a folder.</summary>
		public void NewRuleFor(string folder)
		{
			ViewModel.New();
			ViewModel.Folder = folder;
		}

		private void New_Click(object sender, RoutedEventArgs e)
			=> ViewModel.New();

		private void Save_Click(object sender, RoutedEventArgs e)
			=> ViewModel.Save();

		private void Delete_Click(object sender, RoutedEventArgs e)
			=> ViewModel.Delete();

		private async void RunNow_Click(object sender, RoutedEventArgs e)
			=> await ViewModel.RunNowAsync();

		private void BrowseFolder_Click(object sender, RoutedEventArgs e)
		{
			if (PickFolder() is { } folder)
				ViewModel.Folder = folder;
		}

		private void BrowseDestination_Click(object sender, RoutedEventArgs e)
		{
			if (PickFolder() is { } folder)
				ViewModel.Destination = folder;
		}

		private string? PickFolder()
		{
			var dialogs = Ioc.Default.GetRequiredService<ICommonDialogService>();
			return dialogs.Open_FileOpenDialog(WindowHandle, true, [], Environment.SpecialFolder.UserProfile, out var folder) && !string.IsNullOrEmpty(folder) ? folder : null;
		}
	}
}
