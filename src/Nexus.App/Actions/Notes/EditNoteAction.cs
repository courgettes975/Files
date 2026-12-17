// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Services.Notes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Files.App.Actions
{
	/// <summary>
	/// Writes or changes the note of the selected file or folder.
	/// </summary>
	[GeneratedRichCommand]
	internal sealed partial class EditNoteAction : ObservableObject, IAction
	{
		private readonly IContentPageContext context = Ioc.Default.GetRequiredService<IContentPageContext>();

		public string Label
			=> Strings.EditNote.GetLocalizedResource();

		public string Description
			=> Strings.EditNoteDescription.GetLocalizedResource();

		public ActionCategory Category
			=> ActionCategory.FileSystem;

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE70B");

		public bool IsExecutable
			=> context.SelectedItems.Count == 1 && context.PageType is ContentPageTypes.Folder or ContentPageTypes.CloudDrive or ContentPageTypes.Library or ContentPageTypes.SearchResults;

		public EditNoteAction()
		{
			context.PropertyChanged += Context_PropertyChanged;
		}

		public async Task ExecuteAsync(object? parameter = null)
		{
			if (context.SelectedItem?.ItemPath is not { Length: > 0 } path || !SystemIO.Path.Exists(path))
				return;

			var notes = Ioc.Default.GetRequiredService<FileNotesService>();
			var current = await Task.Run(() => notes.Get(path));
			var input = new TextBox
			{
				Text = current,
				AcceptsReturn = true,
				TextWrapping = TextWrapping.Wrap,
				MinHeight = 140,
				MaxHeight = 320,
				MinWidth = 380,
				PlaceholderText = Strings.EditNotePlaceholder.GetLocalizedResource(),
			};
			ScrollViewer.SetVerticalScrollBarVisibility(input, ScrollBarVisibility.Auto);

			var dialog = new ContentDialog
			{
				Title = SystemIO.Path.GetFileName(path.TrimEnd('\\')),
				Content = input,
				PrimaryButtonText = Strings.Save.GetLocalizedResource(),
				SecondaryButtonText = current.Length > 0 ? Strings.Delete.GetLocalizedResource() : string.Empty,
				CloseButtonText = Strings.Cancel.GetLocalizedResource(),
				DefaultButton = ContentDialogButton.Primary,
				XamlRoot = MainWindow.Instance.Content.XamlRoot
			};

			switch (await dialog.TryShowAsync())
			{
				case ContentDialogResult.Primary:
					await notes.SetAsync(path, input.Text);
					break;
				case ContentDialogResult.Secondary:
					await notes.SetAsync(path, string.Empty);
					break;
			}
		}

		private void Context_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(IContentPageContext.SelectedItems) or nameof(IContentPageContext.HasSelection) or nameof(IContentPageContext.PageType))
				OnPropertyChanged(nameof(IsExecutable));
		}
	}
}
