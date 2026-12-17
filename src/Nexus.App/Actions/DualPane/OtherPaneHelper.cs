// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Files.App.Actions
{
	/// <summary>Finds the pane that is not active when two panes are open.</summary>
	internal static class OtherPaneHelper
	{
		public static IShellPage? GetOtherPane(IContentPageContext context)
		{
			if (!context.IsMultiPaneActive || context.ShellPage?.PaneHolder is not { } holder)
				return null;

			var active = holder.ActivePane;
			return holder.GetPanes().FirstOrDefault(pane => !ReferenceEquals(pane, active));
		}

		/// <summary>Folder shown in the other pane, when it is a real folder on disk.</summary>
		public static string? GetOtherFolder(IContentPageContext context)
			=> GetOtherPane(context)?.ShellViewModel?.WorkingDirectory is { Length: > 0 } path && System.IO.Directory.Exists(path)
				? path
				: null;

		public static string? GetActiveFolder(IContentPageContext context)
			=> context.ShellPage?.ShellViewModel?.WorkingDirectory is { Length: > 0 } path && System.IO.Directory.Exists(path)
				? path
				: null;
	}
}
