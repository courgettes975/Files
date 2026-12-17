// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Graphics;
using WinRT;

namespace Files.App.Views.Dashboard
{
	/// <summary>
	/// Opens the NEXUS dashboard window, one at a time.
	/// </summary>
	internal static class DashboardWindow
	{
		private static WindowEx? window;

		[DynamicWindowsRuntimeCast(typeof(Frame))]
		public static void Show()
		{
			if (App.AppModel.IsMainWindowClosed)
				return;

			var themeService = Ioc.Default.GetRequiredService<IAppThemeModeService>();
			var current = window ??= Create(themeService);
			if (current.Content is Frame frame)
			{
				frame.RequestedTheme = themeService.AppThemeMode;
				if (frame.Content is DashboardPage page)
					current.SetTitleBar(page.TitleBarElement);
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
			appWindow.Title = Strings.Dashboard.GetLocalizedResource();
			appWindow.TitleBar.ExtendsContentIntoTitleBar = true;
			appWindow.SetIcon(AppLifecycleHelper.AppIconPath);
			frame.Navigate(typeof(DashboardPage), null, new SuppressNavigationTransitionInfo());
			var page = frame.Content as DashboardPage;
			newWindow.Closed += (_, _) =>
			{
				window = null;
				page?.ViewModel.Dispose();
			};
			appWindow.Resize(new SizeInt32(
				Math.Max(1, Convert.ToInt32(1000 * App.AppModel.AppWindowDPI)),
				Math.Max(1, Convert.ToInt32(720 * App.AppModel.AppWindowDPI))));

			return newWindow;
		}
	}
}
