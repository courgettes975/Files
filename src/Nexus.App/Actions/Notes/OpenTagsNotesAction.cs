// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Views.Notes;

namespace Files.App.Actions
{
	/// <summary>
	/// Opens the list of tagged and noted items, with filters.
	/// </summary>
	[GeneratedRichCommand]
	internal sealed partial class OpenTagsNotesAction : IAction
	{
		private readonly IContentPageContext context = Ioc.Default.GetRequiredService<IContentPageContext>();

		public string Label
			=> Strings.TagsNotesTitle.GetLocalizedResource();

		public string Description
			=> Strings.TagsNotesDescription.GetLocalizedResource();

		public ActionCategory Category
			=> ActionCategory.FileSystem;

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE8EC");

		public Task ExecuteAsync(object? parameter = null)
		{
			var folder = context.Folder?.ItemPath;
			TagsNotesWindow.Show(folder is { Length: > 0 } && SystemIO.Directory.Exists(folder) ? folder : null);
			return Task.CompletedTask;
		}
	}
}
