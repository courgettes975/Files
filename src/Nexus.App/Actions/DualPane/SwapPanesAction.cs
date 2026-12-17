// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Files.App.Actions
{
	/// <summary>Exchanges the folders of the two panes (Ctrl+U in Total Commander).</summary>
	[GeneratedRichCommand]
	internal sealed partial class SwapPanesAction : ObservableObject, IAction
	{
		private readonly IContentPageContext context = Ioc.Default.GetRequiredService<IContentPageContext>();

		public string Label
			=> Strings.SwapPanes.GetLocalizedResource();

		public string Description
			=> Strings.SwapPanesDescription.GetLocalizedResource();

		public ActionCategory Category
			=> ActionCategory.DualPane;

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE8AB");

		public HotKey HotKey
			=> new(Keys.U, KeyModifiers.Ctrl);

		public bool IsExecutable
			=> context.IsMultiPaneActive;

		public SwapPanesAction()
		{
			context.PropertyChanged += Context_PropertyChanged;
		}

		public Task ExecuteAsync(object? parameter = null)
		{
			var holder = context.ShellPage?.PaneHolder;
			var active = holder?.ActivePane;
			var other = OtherPaneHelper.GetOtherPane(context);
			var activePath = active?.ShellViewModel?.WorkingDirectory;
			var otherPath = other?.ShellViewModel?.WorkingDirectory;
			if (holder is null || active is null || string.IsNullOrEmpty(activePath) || string.IsNullOrEmpty(otherPath)
				|| string.Equals(activePath, otherPath, StringComparison.OrdinalIgnoreCase))
				return Task.CompletedTask;

			active.NavigateToPath(otherPath);
			holder.OpenInOtherPane(activePath);
			return Task.CompletedTask;
		}

		private void Context_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(IContentPageContext.ShellPage) or nameof(IContentPageContext.IsMultiPaneActive))
				OnPropertyChanged(nameof(IsExecutable));
		}
	}
}
