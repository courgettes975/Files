// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Views.Network;

namespace Files.App.Actions
{
	[GeneratedRichCommand]
	internal sealed partial class SendToLanPeerAction : ObservableObject, IAction
	{
		private readonly IContentPageContext context = Ioc.Default.GetRequiredService<IContentPageContext>();

		public string Label
			=> Strings.SendToLanPeer.GetLocalizedResource();

		public string Description
			=> Strings.SendToLanPeerDescription.GetLocalizedResource();

		public ActionCategory Category
			=> ActionCategory.FileSystem;

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE724");

		public bool IsExecutable
			=> context.PageType is not (ContentPageTypes.RecycleBin or ContentPageTypes.Home or ContentPageTypes.Ftp or ContentPageTypes.ZipFolder or ContentPageTypes.None) &&
				context.SelectedItems.Any() &&
				context.SelectedItems.All(item => !string.IsNullOrEmpty(item.ItemPath) && !FtpHelpers.IsFtpPath(item.ItemPath));

		public SendToLanPeerAction()
		{
			context.PropertyChanged += Context_PropertyChanged;
		}

		public Task ExecuteAsync(object? parameter = null)
		{
			LanNetworkWindow.Show(context.SelectedItems.Select(item => item.ItemPath).OfType<string>().ToList());
			return Task.CompletedTask;
		}

		private void Context_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(IContentPageContext.SelectedItems) or nameof(IContentPageContext.PageType))
				OnPropertyChanged(nameof(IsExecutable));
		}
	}
}
