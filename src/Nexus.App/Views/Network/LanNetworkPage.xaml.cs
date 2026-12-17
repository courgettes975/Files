// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.ViewModels.Network;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Files.App.Views.Network
{
	/// <summary>
	/// Content of the NEXUS local network window.
	/// </summary>
	public sealed partial class LanNetworkPage : Page
	{
		public LanNetworkViewModel ViewModel { get; }

		public FrameworkElement TitleBarElement
			=> WindowTitleBar;

		public LanNetworkPage()
		{
			ViewModel = new LanNetworkViewModel(Ioc.Default.GetRequiredService<Services.Network.LanNetworkService>());
			InitializeComponent();
		}

		private void MessageTextBox_KeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (e.Key != VirtualKey.Enter)
				return;

			e.Handled = true;
			if (ViewModel.SendMessageCommand.CanExecute(null))
				ViewModel.SendMessageCommand.Execute(null);
		}

		private void CodeTextBox_KeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (e.Key != VirtualKey.Enter)
				return;

			e.Handled = true;
			ViewModel.SubmitCodeCommand.Execute(null);
		}
	}
}
