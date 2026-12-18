// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml.Controls;
using Nexus.Security.Shred;

namespace Files.App.Actions
{
	[GeneratedRichCommand]
	internal sealed partial class SecureDeleteAction : ObservableObject, IAction
	{
		private readonly IContentPageContext context = Ioc.Default.GetRequiredService<IContentPageContext>();
		private static readonly StatusCenterViewModel StatusCenterViewModel = Ioc.Default.GetRequiredService<StatusCenterViewModel>();

		public string Label
			=> Strings.SecureDelete.GetLocalizedResource();

		public string Description
			=> Strings.SecureDeleteDescription.GetLocalizedResource();

		public ActionCategory Category
			=> ActionCategory.FileSystem;

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE74D");

		public HotKey HotKey
			=> new(Keys.D, KeyModifiers.CtrlAltShift);

		public bool IsExecutable
			=> context.HasSelection && context.PageType is ContentPageTypes.Folder or ContentPageTypes.CloudDrive or ContentPageTypes.Library or ContentPageTypes.SearchResults;

		public SecureDeleteAction()
		{
			context.PropertyChanged += Context_PropertyChanged;
		}

		public async Task ExecuteAsync(object? parameter = null)
		{
			// Only real files and folders.
			var paths = context.SelectedItems.Select(item => item.ItemPath).OfType<string>().Where(path => path.Length > 0 && SystemIO.Path.Exists(path)).ToList();
			if (paths.Count == 0)
				return;

			var dialog = new ContentDialog
			{
				Title = Strings.SecureDeleteConfirmTitle.GetLocalizedResource(),
				Content = Strings.SecureDeleteConfirmContent.GetLocalizedFormatResource(paths.Count),
				PrimaryButtonText = Strings.SecureDelete.GetLocalizedResource(),
				SecondaryButtonText = Strings.Cancel.GetLocalizedResource(),
				DefaultButton = ContentDialogButton.Secondary,
				XamlRoot = MainWindow.Instance.Content.XamlRoot
			};

			if (await dialog.TryShowAsync() != ContentDialogResult.Primary)
				return;

			var banner = StatusCenterHelper.AddCard_Delete(ReturnResult.InProgress, null, paths.Count);
			ShredResult? result = null;
			try
			{
				result = await SecureEraser.EraseAsync(paths, cancellationToken: banner.CancellationToken);
			}
			catch (OperationCanceledException)
			{
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "Secure delete failed.");
			}

			StatusCenterViewModel.RemoveItem(banner);
			var status = result is null ? ReturnResult.Cancelled : result.Failures.Count == 0 ? ReturnResult.Success : ReturnResult.Failed;
			StatusCenterHelper.AddCard_Delete(status, null, paths.Count);

			foreach (var (path, error) in result?.Failures ?? [])
				App.Logger.LogWarning("Secure delete could not erase '{Path}': {Error}", LogPathHelper.RedactPath(path), error);
		}

		private void Context_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(IContentPageContext.SelectedItems) or nameof(IContentPageContext.HasSelection) or nameof(IContentPageContext.PageType))
				OnPropertyChanged(nameof(IsExecutable));
		}
	}
}
