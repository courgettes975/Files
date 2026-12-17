// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Views.Terminal;

namespace Files.App.Actions
{
	[GeneratedRichCommand]
	internal sealed partial class OpenIntegratedTerminalAction : IAction
	{
		private readonly IContentPageContext context = Ioc.Default.GetRequiredService<IContentPageContext>();

		public string Label
			=> Strings.TerminalTitle.GetLocalizedResource();

		public string Description
			=> Strings.OpenIntegratedTerminalDescription.GetLocalizedResource();

		public ActionCategory Category
			=> ActionCategory.Open;

		public HotKey HotKey
			=> new(Keys.T, KeyModifiers.AltShift);

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE756");

		public Task ExecuteAsync(object? parameter = null)
		{
			// A selected folder wins over the folder shown in the tab
			var folder = context.SelectedItem is { PrimaryItemAttribute: Windows.Storage.StorageItemTypes.Folder } item
				? item.ItemPath
				: context.Folder?.ItemPath;

			TerminalWindow.Show(System.IO.Directory.Exists(folder) ? folder : null);
			return Task.CompletedTask;
		}
	}
}
