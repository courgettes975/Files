// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Views.History;

namespace Files.App.Actions
{
	[GeneratedRichCommand]
	internal sealed partial class OpenHistoryAction : IAction
	{
		public string Label
			=> Strings.HistoryTitle.GetLocalizedResource();

		public string Description
			=> Strings.OpenHistoryDescription.GetLocalizedResource();

		public ActionCategory Category
			=> ActionCategory.Open;

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE81C");

		public HotKey HotKey
			=> new(Keys.H, KeyModifiers.CtrlShift);

		public Task ExecuteAsync(object? parameter = null)
		{
			HistoryWindow.Show();
			return Task.CompletedTask;
		}
	}
}
