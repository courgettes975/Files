// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Views.DiskSpace;

namespace Files.App.Actions
{
	[GeneratedRichCommand]
	internal sealed partial class OpenDiskSpaceAction : IAction
	{
		private readonly IContentPageContext context = Ioc.Default.GetRequiredService<IContentPageContext>();

		public string Label
			=> Strings.DiskSpaceTitle.GetLocalizedResource();

		public string Description
			=> Strings.OpenDiskSpaceDescription.GetLocalizedResource();

		public ActionCategory Category
			=> ActionCategory.Open;

		public RichGlyph Glyph
			=> new(baseGlyph: "\uEDA2");

		public Task ExecuteAsync(object? parameter = null)
		{
			// A single selected folder, otherwise the folder shown in the tab.
			var folder = context.SelectedItems is [{ PrimaryItemAttribute: Windows.Storage.StorageItemTypes.Folder } selected]
				? selected.ItemPath
				: context.Folder?.ItemPath;

			DiskSpaceWindow.Show(System.IO.Directory.Exists(folder) ? folder : null);
			return Task.CompletedTask;
		}
	}
}
