// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Graphics;
using WinRT;

namespace Files.App.Views.Notes
{
	/// <summary>
	/// Opens the NEXUS tags and notes window, one at a time.
	/// </summary>
	internal static class TagsNotesWindow
	{
		private static WindowEx? window;

		/// <param name="folder">Folder of the current tab, or null.</param>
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
				if (frame.Content is TagsNotesPage page)
				{
					current.SetTitleBar(page.TitleBarElement);
					_ = page.ViewModel.LoadAsync(folder);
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
			appWindow.Title = Strings.TagsNotesTitle.GetLocalizedResource();
			appWindow.TitleBar.ExtendsContentIntoTitleBar = true;
			appWindow.SetIcon(AppLifecycleHelper.AppIconPath);
			frame.Navigate(typeof(TagsNotesPage), null, new SuppressNavigationTransitionInfo());
			var page = frame.Content as TagsNotesPage;
			newWindow.Closed += (_, _) =>
			{
				window = null;
				page?.ViewModel.Dispose();
			};
			appWindow.Resize(new SizeInt32(
				Math.Max(1, Convert.ToInt32(900 * App.AppModel.AppWindowDPI)),
				Math.Max(1, Convert.ToInt32(700 * App.AppModel.AppWindowDPI))));

			return newWindow;
		}
	}
}
