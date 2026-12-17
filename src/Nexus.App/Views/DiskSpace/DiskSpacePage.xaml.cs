// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.ViewModels.DiskSpace;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Nexus.Operations.Space;
using Windows.UI;

namespace Files.App.Views.DiskSpace
{
	/// <summary>
	/// Content of the NEXUS disk space window.
	/// </summary>
	public sealed partial class DiskSpacePage : Page
	{
		// Folders and files get different hues; the shade changes from one block to the next.
		private static readonly Color[] FolderColors =
		[
			Color.FromArgb(255, 0x3A, 0x7B, 0xD5),
			Color.FromArgb(255, 0x2E, 0x9E, 0x8F),
			Color.FromArgb(255, 0x6B, 0x5B, 0xC9),
			Color.FromArgb(255, 0x3F, 0x8F, 0xB8),
			Color.FromArgb(255, 0x5A, 0x9E, 0x4B),
			Color.FromArgb(255, 0x8A, 0x5B, 0xA8),
		];

		private static readonly Color FileColor = Color.FromArgb(255, 0x8C, 0x8C, 0x8C);

		public DiskSpaceViewModel ViewModel { get; } = new();

		public FrameworkElement TitleBarElement
			=> WindowTitleBar;

		/// <summary>Handle of the window, for the folder picker.</summary>
		public nint WindowHandle { get; set; }

		public DiskSpacePage()
		{
			InitializeComponent();
			ViewModel.ItemsChanged += (_, _) => DrawTreemap();
		}

		/// <summary>Sets the folder and starts the analysis.</summary>
		public async void Start(string? folder)
		{
			if (!string.IsNullOrEmpty(folder))
				ViewModel.RootPath = folder;

			if (ViewModel.IsIdle && !string.IsNullOrEmpty(ViewModel.RootPath))
				await ViewModel.ScanAsync();
		}

		private async void Scan_Click(object sender, RoutedEventArgs e)
			=> await ViewModel.ScanAsync();

		private void Cancel_Click(object sender, RoutedEventArgs e)
			=> ViewModel.Cancel();

		private async void Browse_Click(object sender, RoutedEventArgs e)
		{
			var dialogs = Ioc.Default.GetRequiredService<ICommonDialogService>();
			if (dialogs.Open_FileOpenDialog(WindowHandle, true, [], Environment.SpecialFolder.UserProfile, out var folder) && !string.IsNullOrEmpty(folder))
			{
				ViewModel.RootPath = folder;
				await ViewModel.ScanAsync();
			}
		}

		private void Breadcrumb_ItemClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
		{
			if (args.Item is SpaceNode node)
				ViewModel.GoTo(node);
		}

		private void ItemsList_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
		{
			if ((e.OriginalSource as FrameworkElement)?.DataContext is SpaceItem item)
				Open(item.Node);
		}

		private void LargestFiles_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
		{
			if ((e.OriginalSource as FrameworkElement)?.DataContext is SpaceItem item)
				_ = ViewModel.OpenInExplorerAsync(item.Node);
		}

		private async void FindDuplicates_Click(object sender, RoutedEventArgs e)
			=> await ViewModel.FindDuplicatesAsync();

		private void KeepNewest_Click(object sender, RoutedEventArgs e)
			=> ViewModel.SelectExtraCopies(keepNewest: true);

		private void KeepOldest_Click(object sender, RoutedEventArgs e)
			=> ViewModel.SelectExtraCopies(keepNewest: false);

		private async void Recycle_Click(object sender, RoutedEventArgs e)
			=> await ViewModel.RecycleSelectedAsync();

		private async void OpenDuplicateFolder_Click(object sender, RoutedEventArgs e)
		{
			if ((sender as FrameworkElement)?.DataContext is DuplicateFileItem item && System.IO.Directory.Exists(item.Folder))
				await NavigationHelpers.OpenPathInNewTab(item.Folder, true);
		}

		private void Open(SpaceNode node)
		{
			if (node.IsFolder)
				ViewModel.GoTo(node);
			else
				_ = ViewModel.OpenInExplorerAsync(node);
		}

		private void TreemapCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
			=> DrawTreemap();

		private void DrawTreemap()
		{
			TreemapCanvas.Children.Clear();
			var items = ViewModel.Items;
			var width = TreemapCanvas.ActualWidth;
			var height = TreemapCanvas.ActualHeight;
			if (items.Count == 0 || width < 10 || height < 10)
				return;

			var rects = Treemap.Layout(items.Select(item => (double)item.Node.Size).ToList(), width, height);
			var textBrush = new SolidColorBrush(Colors.White);
			var borderBrush = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"];
			foreach (var rect in rects)
			{
				var item = items[rect.Index];
				var color = item.Node.IsFolder ? FolderColors[rect.Index % FolderColors.Length] : FileColor;
				var block = new Grid
				{
					Width = Math.Max(0, rect.Width),
					Height = Math.Max(0, rect.Height),
					Background = new SolidColorBrush(color),
					BorderBrush = borderBrush,
					BorderThickness = new Thickness(1),
					DataContext = item,
				};

				if (rect.Width > 60 && rect.Height > 30)
				{
					block.Children.Add(new TextBlock
					{
						Text = $"{item.Name}\n{item.SizeText}",
						Foreground = textBrush,
						Margin = new Thickness(6, 4, 6, 4),
						FontSize = 12,
						TextTrimming = TextTrimming.CharacterEllipsis,
						TextWrapping = TextWrapping.NoWrap,
					});
				}

				ToolTipService.SetToolTip(block, $"{item.Name}\n{item.SizeText} ({item.PercentText})");
				block.Tapped += (_, _) => ItemsList.SelectedItem = item;
				block.DoubleTapped += (_, _) => Open(item.Node);
				Canvas.SetLeft(block, rect.X);
				Canvas.SetTop(block, rect.Y);
				TreemapCanvas.Children.Add(block);
			}
		}
	}
}
