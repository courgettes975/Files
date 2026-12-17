// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Graphics;
using WinRT;

namespace Files.App.Views.Network
{
	/// <summary>
	/// Opens the NEXUS local network window, one at a time.
	/// </summary>
	internal static class LanNetworkWindow
	{
		private static WindowEx? window;

		/// <param name="filesToSend">Files and folders to send, chosen in the explorer; null to keep the current choice.</param>
		[DynamicWindowsRuntimeCast(typeof(Frame))]
		public static void Show(IReadOnlyList<string>? filesToSend = null)
		{
			if (App.AppModel.IsMainWindowClosed)
				return;

			var themeService = Ioc.Default.GetRequiredService<IAppThemeModeService>();
			var current = window ??= Create(themeService);
			if (current.Content is Frame frame)
			{
				frame.RequestedTheme = themeService.AppThemeMode;
				if (frame.Content is LanNetworkPage page)
				{
					current.SetTitleBar(page.TitleBarElement);
					if (filesToSend is not null)
						page.ViewModel.FilesToSend = filesToSend;
				}
			}

			themeService.SetAppThemeMode(current, current.AppWindow.TitleBar, themeService.AppThemeMode, callThemeModeChangedEvent: false);
			current.AppWindow.Show();
			current.Activate();
		}

		private static WindowEx Create(IAppThemeModeService themeService)
		{
			var frame = new Frame { RequestedTheme = themeService.AppThemeMode };
			var newWindow = new WindowEx(640, 420)
			{
				ExtendsContentIntoTitleBar = true,
				Content = frame,
				SystemBackdrop = new AppSystemBackdrop(true),
			};
			newWindow.Closed += (_, _) => window = null;

			var appWindow = newWindow.AppWindow;
			appWindow.Title = Strings.LanNetwork.GetLocalizedResource();
			appWindow.TitleBar.ExtendsContentIntoTitleBar = true;
			appWindow.SetIcon(AppLifecycleHelper.AppIconPath);
			frame.Navigate(typeof(LanNetworkPage), null, new SuppressNavigationTransitionInfo());
			appWindow.Resize(new SizeInt32(
				Math.Max(1, Convert.ToInt32(900 * App.AppModel.AppWindowDPI)),
				Math.Max(1, Convert.ToInt32(620 * App.AppModel.AppWindowDPI))));

			return newWindow;
		}
	}
}
