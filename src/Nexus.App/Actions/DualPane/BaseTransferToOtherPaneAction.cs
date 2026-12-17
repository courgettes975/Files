// Copyright (c) NEXUS
// Licensed under the MIT License.

using Windows.Storage;

namespace Files.App.Actions
{
	/// <summary>Copies or moves the selection to the folder of the other pane, like F5 and F6 in Total Commander.</summary>
	internal abstract partial class BaseTransferToOtherPaneAction : ObservableObject, IAction
	{
		protected readonly IContentPageContext context = Ioc.Default.GetRequiredService<IContentPageContext>();

		public abstract string Label { get; }

		public abstract string Description { get; }

		public abstract RichGlyph Glyph { get; }

		public abstract HotKey HotKey { get; }

		public ActionCategory Category
			=> ActionCategory.DualPane;

		public bool IsExecutable
			=> context.HasSelection
			&& context.PageType is not (ContentPageTypes.RecycleBin or ContentPageTypes.SearchResults or ContentPageTypes.Home)
			&& OtherPaneHelper.GetOtherFolder(context) is { } other
			&& !string.Equals(other, context.ShellPage?.ShellViewModel?.WorkingDirectory, StringComparison.OrdinalIgnoreCase);

		protected BaseTransferToOtherPaneAction()
		{
			context.PropertyChanged += Context_PropertyChanged;
		}

		protected abstract Task<ReturnResult> TransferAsync(IFilesystemHelpers helpers, IReadOnlyList<IStorageItemWithPath> items, IEnumerable<string> destinations);

		public async Task ExecuteAsync(object? parameter = null)
		{
			if (context.ShellPage is not { } page || OtherPaneHelper.GetOtherFolder(context) is not { } target)
				return;

			var items = context.SelectedItems
				.Where(item => !string.IsNullOrEmpty(item.ItemPath))
				.Select(item => StorageHelpers.FromPathAndType(
					item.ItemPath!,
					item.PrimaryItemAttribute == StorageItemTypes.File ? FilesystemItemType.File : FilesystemItemType.Directory))
				.ToList();
			if (items.Count == 0)
				return;

			await TransferAsync(page.FilesystemHelpers, items, items.Select(item => PathNormalization.Combine(target, item.Name)));
		}

		private void Context_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			switch (e.PropertyName)
			{
				case nameof(IContentPageContext.ShellPage):
				case nameof(IContentPageContext.PageType):
				case nameof(IContentPageContext.HasSelection):
				case nameof(IContentPageContext.IsMultiPaneActive):
				case nameof(IContentPageContext.Folder):
					OnPropertyChanged(nameof(IsExecutable));
					break;
			}
		}
	}
}
