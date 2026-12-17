// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Graphics;
using WinRT;
using WinRT.Interop;

namespace Files.App.Views.DiskSpace
{
	/// <summary>
	/// Opens the NEXUS disk space window, one at a time.
	/// </summary>
	internal static class DiskSpaceWindow
	{
		private static WindowEx? window;

		/// <param name="folder">Folder to analyse, or null to keep the current one.</param>
		[DynamicWindowsRuntimeCast(typeof(Frame))]
		public static void Show(string? folder)
		{
			if (App.AppModel.IsMainWindowClosed)
				return;

			var themeService = Ioc.Default.GetRequiredService<IAppThemeModeService>();
			var current = window ??= Create(themeService);
			if (current.Content is Frame frame)
			{
				frame.RequestedTheme = themeService.AppThemeMode;
				if (frame.Content is DiskSpacePage page)
				{
					current.SetTitleBar(page.TitleBarElement);
					page.WindowHandle = WindowNative.GetWindowHandle(current);
					page.Start(folder);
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
			appWindow.Title = Strings.DiskSpaceTitle.GetLocalizedResource();
			appWindow.TitleBar.ExtendsContentIntoTitleBar = true;
			appWindow.SetIcon(AppLifecycleHelper.AppIconPath);
			frame.Navigate(typeof(DiskSpacePage), null, new SuppressNavigationTransitionInfo());
			var page = frame.Content as DiskSpacePage;
			newWindow.Closed += (_, _) =>
			{
				window = null;
				page?.ViewModel.Dispose();
			};
			appWindow.Resize(new SizeInt32(
				Math.Max(1, Convert.ToInt32(860 * App.AppModel.AppWindowDPI)),
				Math.Max(1, Convert.ToInt32(620 * App.AppModel.AppWindowDPI))));

			return newWindow;
		}
	}
}
