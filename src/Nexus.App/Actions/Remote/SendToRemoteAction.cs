// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Views.Remote;

namespace Files.App.Actions
{
	[GeneratedRichCommand]
	internal sealed partial class SendToRemoteAction : ObservableObject, IAction
	{
		private readonly IContentPageContext context = Ioc.Default.GetRequiredService<IContentPageContext>();

		public string Label
			=> Strings.SendToRemote.GetLocalizedResource();

		public string Description
			=> Strings.SendToRemoteDescription.GetLocalizedResource();

		public ActionCategory Category
			=> ActionCategory.FileSystem;

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE898");

		public bool IsExecutable
			=> context.PageType is not (ContentPageTypes.RecycleBin or ContentPageTypes.Home or ContentPageTypes.Ftp or ContentPageTypes.ZipFolder or ContentPageTypes.None) &&
				context.SelectedItems.Any() &&
				context.SelectedItems.All(item => !string.IsNullOrEmpty(item.ItemPath) && !FtpHelpers.IsFtpPath(item.ItemPath));

		public SendToRemoteAction()
		{
			context.PropertyChanged += Context_PropertyChanged;
		}

		public Task ExecuteAsync(object? parameter = null)
		{
			RemoteConnectionsWindow.Show(context.SelectedItems.Select(item => item.ItemPath).OfType<string>().ToList());
			return Task.CompletedTask;
		}

		private void Context_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(IContentPageContext.SelectedItems) or nameof(IContentPageContext.PageType))
				OnPropertyChanged(nameof(IsExecutable));
		}
	}
}
