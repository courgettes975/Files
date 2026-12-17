// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Graphics;
using WinRT;

namespace Files.App.Views.Terminal
{
	/// <summary>
	/// Opens integrated terminal windows, one per call.
	/// </summary>
	internal static class TerminalWindow
	{
		/// <param name="folder">Folder the shell starts in, or null for the user profile.</param>
		[DynamicWindowsRuntimeCast(typeof(Frame))]
		public static void Show(string? folder)
		{
			if (App.AppModel.IsMainWindowClosed)
				return;

			var themeService = Ioc.Default.GetRequiredService<IAppThemeModeService>();
			var frame = new Frame { RequestedTheme = themeService.AppThemeMode };
			var window = new WindowEx(480, 320)
			{
				ExtendsContentIntoTitleBar = true,
				Content = frame,
				SystemBackdrop = new AppSystemBackdrop(true),
			};
			var appWindow = window.AppWindow;
			appWindow.Title = Strings.TerminalTitle.GetLocalizedResource();
			appWindow.TitleBar.ExtendsContentIntoTitleBar = true;
			appWindow.SetIcon(AppLifecycleHelper.AppIconPath);
			frame.Navigate(typeof(TerminalPage), null, new SuppressNavigationTransitionInfo());

			if (frame.Content is TerminalPage page)
			{
				window.SetTitleBar(page.TitleBarElement);
				page.TitleChanged += (_, title) => appWindow.Title = title;
				page.Start(folder);
				window.Closed += (_, _) => page.Dispose();
			}

			appWindow.Resize(new SizeInt32(
				Math.Max(1, Convert.ToInt32(900 * App.AppModel.AppWindowDPI)),
				Math.Max(1, Convert.ToInt32(560 * App.AppModel.AppWindowDPI))));

			themeService.SetAppThemeMode(window, appWindow.TitleBar, themeService.AppThemeMode, callThemeModeChangedEvent: false);
			appWindow.Show();
			window.Activate();
		}
	}
}
