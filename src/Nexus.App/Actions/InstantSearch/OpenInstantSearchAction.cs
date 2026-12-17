// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Views.InstantSearch;

namespace Files.App.Actions
{
	[GeneratedRichCommand]
	internal sealed partial class OpenInstantSearchAction : IAction
	{
		public string Label
			=> Strings.InstantSearch.GetLocalizedResource();

		public string Description
			=> Strings.OpenInstantSearchDescription.GetLocalizedResource();

		public ActionCategory Category
			=> ActionCategory.Open;

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE721");

		public HotKey HotKey
			=> new(Keys.F, KeyModifiers.CtrlAlt);

		public Task ExecuteAsync(object? parameter = null)
		{
			InstantSearchWindow.Show();
			return Task.CompletedTask;
		}
	}
}
