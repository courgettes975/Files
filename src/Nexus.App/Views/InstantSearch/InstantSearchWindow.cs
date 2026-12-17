// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Graphics;
using WinRT;
using WinRT.Interop;

namespace Files.App.Views.InstantSearch
{
	/// <summary>
	/// Opens the NEXUS instant search window, one at a time.
	/// </summary>
	internal static class InstantSearchWindow
	{
		private static WindowEx? window;

		/// <param name="query">Text to search, or null to keep the current one.</param>
		[DynamicWindowsRuntimeCast(typeof(Frame))]
		public static void Show(string? query = null)
		{
			if (App.AppModel.IsMainWindowClosed)
				return;

			var themeService = Ioc.Default.GetRequiredService<IAppThemeModeService>();
			var current = window ??= Create(themeService);
			if (current.Content is Frame frame)
			{
				frame.RequestedTheme = themeService.AppThemeMode;
				if (frame.Content is InstantSearchPage page)
				{
					current.SetTitleBar(page.TitleBarElement);
					page.WindowHandle = WindowNative.GetWindowHandle(current);
					if (query is not null)
						page.ViewModel.QueryText = query;

					page.FocusQuery();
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
			appWindow.Title = Strings.InstantSearch.GetLocalizedResource();
			appWindow.TitleBar.ExtendsContentIntoTitleBar = true;
			appWindow.SetIcon(AppLifecycleHelper.AppIconPath);
			frame.Navigate(typeof(InstantSearchPage), null, new SuppressNavigationTransitionInfo());
			var page = frame.Content as InstantSearchPage;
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
