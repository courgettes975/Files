// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Views.Shares;

namespace Files.App.Actions
{
	[GeneratedRichCommand]
	internal sealed partial class OpenSharedFoldersAction : IAction
	{
		public string Label
			=> Strings.SharesTitle.GetLocalizedResource();

		public string Description
			=> Strings.OpenSharedFoldersDescription.GetLocalizedResource();

		public ActionCategory Category
			=> ActionCategory.Open;

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE8F7");

		public Task ExecuteAsync(object? parameter = null)
		{
			SharedFoldersWindow.Show(null);
			return Task.CompletedTask;
		}
	}
}
