// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Views.Sync;
using Windows.Storage;

namespace Files.App.Actions
{
	[GeneratedRichCommand]
	internal sealed partial class SyncFoldersAction : ObservableObject, IAction
	{
		private readonly IContentPageContext context = Ioc.Default.GetRequiredService<IContentPageContext>();

		public string Label
			=> Strings.SyncFolders.GetLocalizedResource();

		public string Description
			=> Strings.SyncFoldersDescription.GetLocalizedResource();

		public ActionCategory Category
			=> ActionCategory.FileSystem;

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE895");

		/// <summary>From the background of a folder, or on one selected folder (used as the left side).</summary>
		public bool IsExecutable
			=> context.SelectedItems.Count == 0
			|| context.SelectedItems.Count == 1 && context.SelectedItems[0].PrimaryItemAttribute == StorageItemTypes.Folder;

		public SyncFoldersAction()
		{
			context.PropertyChanged += Context_PropertyChanged;
		}

		public Task ExecuteAsync(object? parameter = null)
		{
			var left = context.SelectedItems.Count == 1 ? context.SelectedItem?.ItemPath : context.Folder?.ItemPath;
			FolderSyncWindow.Show(left is { Length: > 0 } && System.IO.Directory.Exists(left) ? left : null);
			return Task.CompletedTask;
		}

		private void Context_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(IContentPageContext.SelectedItems) or nameof(IContentPageContext.HasSelection))
				OnPropertyChanged(nameof(IsExecutable));
		}
	}
}
