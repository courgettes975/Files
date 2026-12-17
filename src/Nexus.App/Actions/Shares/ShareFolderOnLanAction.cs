// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Views.Shares;
using Windows.Storage;

namespace Files.App.Actions
{
	[GeneratedRichCommand]
	internal sealed partial class ShareFolderOnLanAction : ObservableObject, IAction
	{
		private readonly IContentPageContext context = Ioc.Default.GetRequiredService<IContentPageContext>();

		public string Label
			=> Strings.ShareFolderOnLan.GetLocalizedResource();

		public string Description
			=> Strings.ShareFolderOnLanDescription.GetLocalizedResource();

		public ActionCategory Category
			=> ActionCategory.FileSystem;

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE8F7");

		public bool IsExecutable
			=> context.SelectedItems.Count == 1 &&
				context.SelectedItem?.PrimaryItemAttribute == StorageItemTypes.Folder &&
				System.IO.Directory.Exists(context.SelectedItem.ItemPath);

		public ShareFolderOnLanAction()
		{
			context.PropertyChanged += Context_PropertyChanged;
		}

		public Task ExecuteAsync(object? parameter = null)
		{
			if (IsExecutable && context.SelectedItem is { } item)
				SharedFoldersWindow.Show(item.ItemPath);

			return Task.CompletedTask;
		}

		private void Context_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(IContentPageContext.SelectedItems) or nameof(IContentPageContext.SelectedItem))
				OnPropertyChanged(nameof(IsExecutable));
		}
	}
}
