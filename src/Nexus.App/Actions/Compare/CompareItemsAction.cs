// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Views.Compare;

namespace Files.App.Actions
{
	[GeneratedRichCommand]
	internal sealed partial class CompareItemsAction : ObservableObject, IAction
	{
		private readonly IContentPageContext context = Ioc.Default.GetRequiredService<IContentPageContext>();

		public string Label
			=> Strings.CompareItems.GetLocalizedResource();

		public string Description
			=> Strings.CompareItemsDescription.GetLocalizedResource();

		public ActionCategory Category
			=> ActionCategory.FileSystem;

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE8F1");

		/// <summary>One item (the other side is chosen in the window) or two files or two folders.</summary>
		public bool IsExecutable
			=> context.SelectedItems.Count switch
			{
				1 => true,
				2 => context.SelectedItems[0].PrimaryItemAttribute == context.SelectedItems[1].PrimaryItemAttribute,
				_ => false,
			};

		public CompareItemsAction()
		{
			context.PropertyChanged += Context_PropertyChanged;
		}

		public Task ExecuteAsync(object? parameter = null)
		{
			var paths = context.SelectedItems.Select(item => item.ItemPath).OfType<string>().Where(path => path.Length > 0 && System.IO.Path.Exists(path)).ToList();
			if (paths.Count is 1 or 2)
				CompareWindow.Show(paths[0], paths.Count == 2 ? paths[1] : null);

			return Task.CompletedTask;
		}

		private void Context_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(IContentPageContext.SelectedItems) or nameof(IContentPageContext.HasSelection))
				OnPropertyChanged(nameof(IsExecutable));
		}
	}
}
