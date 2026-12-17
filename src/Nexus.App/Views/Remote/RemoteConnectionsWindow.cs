// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Graphics;
using WinRT;
using WinRT.Interop;

namespace Files.App.Views.Remote
{
	/// <summary>
	/// Opens the NEXUS remote connections window, one at a time.
	/// </summary>
	internal static class RemoteConnectionsWindow
	{
		private static WindowEx? window;

		/// <param name="filesToUpload">Files and folders to send, chosen in the explorer; null to keep the current choice.</param>
		[DynamicWindowsRuntimeCast(typeof(Frame))]
		public static void Show(IReadOnlyList<string>? filesToUpload = null)
		{
			if (App.AppModel.IsMainWindowClosed)
				return;

			var themeService = Ioc.Default.GetRequiredService<IAppThemeModeService>();
			var current = window ??= Create(themeService);
			if (current.Content is Frame frame)
			{
				frame.RequestedTheme = themeService.AppThemeMode;
				if (frame.Content is RemoteConnectionsPage page)
				{
					current.SetTitleBar(page.TitleBarElement);
					page.WindowHandle = WindowNative.GetWindowHandle(current);
					if (filesToUpload is not null)
						page.ViewModel.FilesToUpload = filesToUpload;
				}
			}

			themeService.SetAppThemeMode(current, current.AppWindow.TitleBar, themeService.AppThemeMode, callThemeModeChangedEvent: false);
			current.AppWindow.Show();
			current.Activate();
		}

		[DynamicWindowsRuntimeCast(typeof(Frame))]
		private static WindowEx Create(IAppThemeModeService themeService)
		{
			var frame = new Frame { RequestedTheme = themeService.AppThemeMode };
			var newWindow = new WindowEx(640, 420)
			{
				ExtendsContentIntoTitleBar = true,
				Content = frame,
				SystemBackdrop = new AppSystemBackdrop(true),
			};
			var appWindow = newWindow.AppWindow;
			appWindow.Title = Strings.RemoteConnections.GetLocalizedResource();
			appWindow.TitleBar.ExtendsContentIntoTitleBar = true;
			appWindow.SetIcon(AppLifecycleHelper.AppIconPath);
			frame.Navigate(typeof(RemoteConnectionsPage), null, new SuppressNavigationTransitionInfo());
			var page = frame.Content as RemoteConnectionsPage;
			newWindow.Closed += async (_, _) =>
			{
				window = null;
				if (page is not null)
					await page.ViewModel.CloseAsync();
			};
			appWindow.Resize(new SizeInt32(
				Math.Max(1, Convert.ToInt32(980 * App.AppModel.AppWindowDPI)),
				Math.Max(1, Convert.ToInt32(640 * App.AppModel.AppWindowDPI))));

			return newWindow;
		}
	}
}
