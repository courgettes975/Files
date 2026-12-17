// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.ViewModels.Dashboard;
using Files.App.Views.DiskSpace;
using Files.App.Views.Sync;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Files.App.Views.Dashboard
{
	/// <summary>
	/// Content of the NEXUS dashboard window.
	/// </summary>
	public sealed partial class DashboardPage : Page
	{
		private readonly ICommandManager _commands = Ioc.Default.GetRequiredService<ICommandManager>();

		public DashboardViewModel ViewModel { get; } = new();

		public FrameworkElement TitleBarElement
			=> WindowTitleBar;

		public string LanLabel
			=> _commands.OpenLanNetwork.Label;

		public string SyncLabel
			=> _commands.SyncFolders.Label;

		public string DiskSpaceLabel
			=> _commands.OpenDiskSpace.Label;

		public DashboardPage()
		{
			InitializeComponent();
		}

		private async void OpenLan_Click(object sender, RoutedEventArgs e)
			=> await _commands.OpenLanNetwork.ExecuteAsync();

		// Opened directly so that the folder of the current tab is not used.
		private void OpenSync_Click(object sender, RoutedEventArgs e)
			=> FolderSyncWindow.Show(null);

		private void OpenDiskSpace_Click(object sender, RoutedEventArgs e)
			=> DiskSpaceWindow.Show(null);
	}
}
