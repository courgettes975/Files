// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nexus.Operations.Images;

namespace Files.App.Actions
{
	/// <summary>
	/// Resizes, converts and compresses the selected images into a new folder.
	/// </summary>
	[GeneratedRichCommand]
	internal sealed partial class ImageToolsAction : ObservableObject, IAction
	{
		private static readonly int[] Sizes = [0, 3840, 2560, 1920, 1280, 800];
		private static readonly ImageFormat[] Formats = [ImageFormat.Keep, ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.Tiff, ImageFormat.Bmp, ImageFormat.Gif];

		private readonly IContentPageContext context = Ioc.Default.GetRequiredService<IContentPageContext>();
		private static readonly StatusCenterViewModel StatusCenterViewModel = Ioc.Default.GetRequiredService<StatusCenterViewModel>();

		public string Label
			=> Strings.ImageTools.GetLocalizedResource();

		public string Description
			=> Strings.ImageToolsDescription.GetLocalizedResource();

		public ActionCategory Category
			=> ActionCategory.FileSystem;

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE91B");

		public bool IsExecutable
			=> context.HasSelection && context.SelectedItems.All(item => ImageBatch.SupportedExtensions.Contains(item.FileExtension ?? string.Empty));

		public ImageToolsAction()
		{
			context.PropertyChanged += Context_PropertyChanged;
		}

		public async Task ExecuteAsync(object? parameter = null)
		{
			var files = context.SelectedItems.Select(item => item.ItemPath).OfType<string>().Where(SystemIO.File.Exists).ToList();
			if (files.Count == 0)
				return;

			var defaultFolder = SystemIO.Path.Combine(SystemIO.Path.GetDirectoryName(files[0])!, Strings.ImageToolsDefaultFolder.GetLocalizedResource());
			var size = new ComboBox
			{
				Header = Strings.ImageToolsSize.GetLocalizedResource(),
				ItemsSource = Sizes.Select(s => s == 0 ? Strings.ImageToolsKeepSize.GetLocalizedResource() : Strings.ImageToolsMaxSide.GetLocalizedFormatResource(s)).ToList(),
				SelectedIndex = 3,
				MinWidth = 260,
			};
			var format = new ComboBox
			{
				Header = Strings.ImageToolsFormat.GetLocalizedResource(),
				ItemsSource = Formats.Select(f => f == ImageFormat.Keep ? Strings.ImageToolsKeepFormat.GetLocalizedResource() : f.ToString().ToUpperInvariant()).ToList(),
				SelectedIndex = 0,
				MinWidth = 260,
			};
			var quality = new Slider
			{
				Header = Strings.ImageToolsQuality.GetLocalizedResource(),
				Minimum = 30,
				Maximum = 100,
				Value = 85,
				StepFrequency = 5,
			};
			var output = new TextBox
			{
				Header = Strings.ImageToolsOutput.GetLocalizedResource(),
				Text = defaultFolder,
			};
			var hint = new TextBlock
			{
				Text = Strings.ImageToolsHint.GetLocalizedResource(),
				TextWrapping = TextWrapping.Wrap,
				Opacity = 0.7,
			};

			var dialog = new ContentDialog
			{
				Title = Strings.ImageToolsTitle.GetLocalizedFormatResource(files.Count),
				Content = new StackPanel { Spacing = 12, Children = { size, format, quality, output, hint } },
				PrimaryButtonText = Strings.ImageToolsRun.GetLocalizedResource(),
				CloseButtonText = Strings.Cancel.GetLocalizedResource(),
				DefaultButton = ContentDialogButton.Primary,
				XamlRoot = MainWindow.Instance.Content.XamlRoot
			};

			if (await dialog.TryShowAsync() != ContentDialogResult.Primary)
				return;

			var options = new ImageBatchOptions
			{
				MaxSide = Sizes[Math.Max(0, size.SelectedIndex)],
				Format = Formats[Math.Max(0, format.SelectedIndex)],
				Quality = (int)quality.Value,
				OutputFolder = string.IsNullOrWhiteSpace(output.Text) ? defaultFolder : output.Text.Trim().Trim('"'),
			};

			var banner = StatusCenterViewModel.AddItem(
				"StatusCenter_ImageToolsInProgress_Header", string.Empty, ReturnResult.InProgress, FileOperationType.Copy,
				files, [options.OutputFolder], false, files.Count, 0, new CancellationTokenSource());
			ImageBatchResult? result = null;
			try
			{
				result = await ImageBatch.RunAsync(files, options, null, banner.CancellationToken);
			}
			catch (OperationCanceledException)
			{
			}
			catch (Exception ex) when (ex is SystemIO.IOException or UnauthorizedAccessException)
			{
				App.Logger.LogWarning(ex, "Image tools could not write to the output folder");
			}
			finally
			{
				StatusCenterViewModel.RemoveItem(banner);
			}

			var status = result is null ? ReturnResult.Cancelled : result.Failures.Count == 0 ? ReturnResult.Success : ReturnResult.Failed;
			var header = status switch
			{
				ReturnResult.Success => "StatusCenter_ImageToolsComplete_Header",
				ReturnResult.Failed => "StatusCenter_ImageToolsFailed_Header",
				_ => "StatusCenter_ImageToolsCanceled_Header",
			};
			StatusCenterViewModel.AddItem(header, string.Empty, status, FileOperationType.Copy, files, [options.OutputFolder], false, files.Count);

			foreach (var failure in result?.Failures ?? [])
				App.Logger.LogWarning("Image tools could not convert '{Path}': {Error}", LogPathHelper.RedactPath(failure.Path), failure.Error);

			if (result is { Written.Count: > 0 })
				await NavigationHelpers.OpenPathInNewTab(options.OutputFolder, true);
		}

		private void Context_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(IContentPageContext.SelectedItems) or nameof(IContentPageContext.HasSelection))
				OnPropertyChanged(nameof(IsExecutable));
		}
	}
}
