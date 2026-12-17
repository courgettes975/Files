// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Views.Automation;

namespace Files.App.Actions
{
	[GeneratedRichCommand]
	internal sealed partial class OpenAutomationAction : IAction
	{
		private readonly IContentPageContext context = Ioc.Default.GetRequiredService<IContentPageContext>();

		public string Label
			=> Strings.AutomationTitle.GetLocalizedResource();

		public string Description
			=> Strings.OpenAutomationDescription.GetLocalizedResource();

		public ActionCategory Category
			=> ActionCategory.Open;

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE945");

		public Task ExecuteAsync(object? parameter = null)
		{
			// A new rule starts on the folder shown in the tab.
			var folder = context.Folder?.ItemPath;
			AutomationWindow.Show(System.IO.Directory.Exists(folder) ? folder : null);
			return Task.CompletedTask;
		}
	}
}
