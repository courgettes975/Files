// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Views.Dashboard;

namespace Files.App.Actions
{
	[GeneratedRichCommand]
	internal sealed partial class OpenDashboardAction : IAction
	{
		public string Label
			=> Strings.Dashboard.GetLocalizedResource();

		public string Description
			=> Strings.OpenDashboardDescription.GetLocalizedResource();

		public ActionCategory Category
			=> ActionCategory.Open;

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE9D9");

		public HotKey HotKey
			=> new(Keys.D, KeyModifiers.CtrlAlt);

		public Task ExecuteAsync(object? parameter = null)
		{
			DashboardWindow.Show();
			return Task.CompletedTask;
		}
	}
}
