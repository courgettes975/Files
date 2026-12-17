// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Graphics;
using WinRT;
using WinRT.Interop;

namespace Files.App.Views.Sync
{
	/// <summary>
	/// Opens the NEXUS folder synchronisation window, one at a time.
	/// </summary>
	internal static class FolderSyncWindow
	{
		private static WindowEx? window;

		/// <param name="left">Folder to start a new job from, or null.</param>
		[DynamicWindowsRuntimeCast(typeof(Frame))]
		public static void Show(string? left)
		{
			if (App.AppModel.IsMainWindowClosed)
				return;

			var themeService = Ioc.Default.GetRequiredService<IAppThemeModeService>();
			var current = window ??= Create(themeService);
			if (current.Content is Frame frame)
			{
				frame.RequestedTheme = themeService.AppThemeMode;
				if (frame.Content is FolderSyncPage page)
				{
					current.SetTitleBar(page.TitleBarElement);
					page.WindowHandle = WindowNative.GetWindowHandle(current);
					if (left is not null)
						page.ViewModel.New(left);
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
			appWindow.Title = Strings.SyncTitle.GetLocalizedResource();
			appWindow.TitleBar.ExtendsContentIntoTitleBar = true;
			appWindow.SetIcon(AppLifecycleHelper.AppIconPath);
			frame.Navigate(typeof(FolderSyncPage), null, new SuppressNavigationTransitionInfo());
			var page = frame.Content as FolderSyncPage;
			newWindow.Closed += (_, _) =>
			{
				window = null;
				page?.ViewModel.Dispose();
			};
			appWindow.Resize(new SizeInt32(
				Math.Max(1, Convert.ToInt32(960 * App.AppModel.AppWindowDPI)),
				Math.Max(1, Convert.ToInt32(700 * App.AppModel.AppWindowDPI))));

			return newWindow;
		}
	}
}
