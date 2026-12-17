// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Views.BulkRename;

namespace Files.App.Actions
{
	[GeneratedRichCommand]
	internal sealed partial class OpenBulkRenameAction : ObservableObject, IAction
	{
		private readonly IContentPageContext context;

		public string Label
			=> Strings.BulkRenameTitle.GetLocalizedResource();

		public string Description
			=> Strings.OpenBulkRenameDescription.GetLocalizedResource();

		public ActionCategory Category
			=> ActionCategory.FileSystem;

		public HotKey HotKey
			=> new(Keys.F2, KeyModifiers.CtrlShift);

		public RichGlyph Glyph
			=> new(themedIconStyle: "App.ThemedIcons.Rename");

		public bool IsExecutable =>
			context.HasSelection &&
			context.PageType is not (ContentPageTypes.None or ContentPageTypes.Home or ContentPageTypes.RecycleBin or ContentPageTypes.ZipFolder or ContentPageTypes.ReleaseNotes or ContentPageTypes.Settings);

		public OpenBulkRenameAction()
		{
			context = Ioc.Default.GetRequiredService<IContentPageContext>();
			context.PropertyChanged += Context_PropertyChanged;
		}

		public Task ExecuteAsync(object? parameter = null)
		{
			var paths = context.SelectedItems.Select(item => item.ItemPath).OfType<string>().ToList();
			if (paths.Count > 0)
				BulkRenameWindow.Show(paths);

			return Task.CompletedTask;
		}

		private void Context_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			switch (e.PropertyName)
			{
				case nameof(IContentPageContext.PageType):
				case nameof(IContentPageContext.HasSelection):
					OnPropertyChanged(nameof(IsExecutable));
					break;
			}
		}
	}
}
