// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Views.Compare;

namespace Files.App.Actions
{
	/// <summary>Opens the folder comparison on the folders of the two panes.</summary>
	[GeneratedRichCommand]
	internal sealed partial class ComparePanesAction : ObservableObject, IAction
	{
		private readonly IContentPageContext context = Ioc.Default.GetRequiredService<IContentPageContext>();

		public string Label
			=> Strings.ComparePanes.GetLocalizedResource();

		public string Description
			=> Strings.ComparePanesDescription.GetLocalizedResource();

		public ActionCategory Category
			=> ActionCategory.DualPane;

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE89A");

		public bool IsExecutable
			=> context.IsMultiPaneActive;

		public ComparePanesAction()
		{
			context.PropertyChanged += Context_PropertyChanged;
		}

		public Task ExecuteAsync(object? parameter = null)
		{
			if (OtherPaneHelper.GetActiveFolder(context) is { } active && OtherPaneHelper.GetOtherFolder(context) is { } other)
			{
				var leftIsActive = context.ShellPage?.PaneHolder?.IsLeftPaneActive ?? true;
				CompareWindow.Show(leftIsActive ? active : other, leftIsActive ? other : active);
			}

			return Task.CompletedTask;
		}

		private void Context_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(IContentPageContext.ShellPage) or nameof(IContentPageContext.IsMultiPaneActive))
				OnPropertyChanged(nameof(IsExecutable));
		}
	}
}
