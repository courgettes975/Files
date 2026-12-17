// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Services.History;
using Files.App.Views.History;
using Microsoft.Extensions.Logging;
using System.IO;

namespace Files.App.Actions
{
	[GeneratedRichCommand]
	internal sealed partial class SaveFileVersionAction : ObservableObject, IAction
	{
		private readonly IContentPageContext context;

		public string Label
			=> Strings.SaveFileVersion.GetLocalizedResource();

		public string Description
			=> Strings.SaveFileVersionDescription.GetLocalizedResource();

		public ActionCategory Category
			=> ActionCategory.FileSystem;

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE81C");

		public bool IsExecutable
			=> context.HasSelection && context.SelectedItems.All(item => item.PrimaryItemAttribute == Windows.Storage.StorageItemTypes.File);

		public SaveFileVersionAction()
		{
			context = Ioc.Default.GetRequiredService<IContentPageContext>();
			context.PropertyChanged += Context_PropertyChanged;
		}

		public async Task ExecuteAsync(object? parameter = null)
		{
			var service = Ioc.Default.GetRequiredService<OperationHistoryService>();
			var paths = context.SelectedItems.Select(item => item.ItemPath).OfType<string>().ToList();
			await Task.Run(() =>
			{
				foreach (var path in paths)
				{
					try
					{
						service.Versions.Save(path);
					}
					catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
					{
						App.Logger.LogInformation(ex, "Could not save a version of {Path}", path);
					}
				}

				service.Versions.Prune();
			});

			HistoryWindow.Show(showVersions: true);
		}

		private void Context_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(IContentPageContext.HasSelection) or nameof(IContentPageContext.SelectedItems))
				OnPropertyChanged(nameof(IsExecutable));
		}
	}
}
