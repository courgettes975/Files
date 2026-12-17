// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Graphics;
using WinRT;

namespace Files.App.Views.BulkRename
{
	/// <summary>
	/// Opens the NEXUS bulk rename window, one at a time.
	/// </summary>
	internal static class BulkRenameWindow
	{
		private static WindowEx? window;

		/// <param name="paths">Files and folders to rename.</param>
		[DynamicWindowsRuntimeCast(typeof(Frame))]
		public static void Show(IReadOnlyList<string> paths)
		{
			if (App.AppModel.IsMainWindowClosed)
				return;

			var themeService = Ioc.Default.GetRequiredService<IAppThemeModeService>();
			var current = window ??= Create(themeService);
			if (current.Content is Frame frame)
			{
				frame.RequestedTheme = themeService.AppThemeMode;
				if (frame.Content is BulkRenamePage page)
				{
					current.SetTitleBar(page.TitleBarElement);
					page.ViewModel.SetItems(paths);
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
			var newWindow = new WindowEx(720, 460)
			{
				ExtendsContentIntoTitleBar = true,
				Content = frame,
				SystemBackdrop = new AppSystemBackdrop(true),
			};
			var appWindow = newWindow.AppWindow;
			appWindow.Title = Strings.BulkRenameTitle.GetLocalizedResource();
			appWindow.TitleBar.ExtendsContentIntoTitleBar = true;
			appWindow.SetIcon(AppLifecycleHelper.AppIconPath);
			frame.Navigate(typeof(BulkRenamePage), null, new SuppressNavigationTransitionInfo());
			newWindow.Closed += (_, _) => window = null;
			appWindow.Resize(new SizeInt32(
				Math.Max(1, Convert.ToInt32(960 * App.AppModel.AppWindowDPI)),
				Math.Max(1, Convert.ToInt32(640 * App.AppModel.AppWindowDPI))));

			return newWindow;
		}
	}
}
