// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Views.Vault;

namespace Files.App.Actions
{
	[GeneratedRichCommand]
	internal sealed partial class AddToVaultAction : ObservableObject, IAction
	{
		private readonly IContentPageContext context = Ioc.Default.GetRequiredService<IContentPageContext>();

		public string Label
			=> Strings.AddToVault.GetLocalizedResource();

		public string Description
			=> Strings.AddToVaultDescription.GetLocalizedResource();

		public ActionCategory Category
			=> ActionCategory.FileSystem;

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE72E");

		public bool IsExecutable
			=> context.HasSelection;

		public AddToVaultAction()
		{
			context.PropertyChanged += Context_PropertyChanged;
		}

		public Task ExecuteAsync(object? parameter = null)
		{
			// Only real files and folders: not library, recycle bin or archive entries.
			var paths = context.SelectedItems.Select(item => item.ItemPath).OfType<string>().Where(path => path.Length > 0 && System.IO.Path.Exists(path)).ToList();
			if (paths.Count > 0)
				VaultWindow.Show(paths);

			return Task.CompletedTask;
		}

		private void Context_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(IContentPageContext.SelectedItems) or nameof(IContentPageContext.HasSelection))
				OnPropertyChanged(nameof(IsExecutable));
		}
	}
}
