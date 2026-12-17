// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.ViewModels.Previews;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace Files.App.UserControls.FilePreviews
{
	public sealed partial class Model3DPreview : UserControl
	{
		private const string ViewerHost = "nexus-viewer.files";
		private const string ModelHost = "nexus-model.files";

		public Model3DPreview(Model3DPreviewViewModel model)
		{
			ViewModel = model;
			InitializeComponent();
			Unloaded += Model3DPreview_Unloaded;
		}

		public Model3DPreviewViewModel ViewModel { get; }

		private async void WebViewControl_Loaded(object sender, RoutedEventArgs e)
		{
			try
			{
				await WebViewControl.EnsureCoreWebView2Async(await WebViewEnvironment.GetAsync());
				if (WebViewControl.CoreWebView2 is not { } core || ViewModel.Item.ItemPath is not { Length: > 0 } path || System.IO.Path.GetDirectoryName(path) is not { } folder)
					return;

				core.Settings.AreDevToolsEnabled = false;
				core.Settings.IsStatusBarEnabled = false;
				core.Settings.AreDefaultContextMenusEnabled = false;
				core.SetVirtualHostNameToFolderMapping(ViewerHost, System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Viewer3D"), CoreWebView2HostResourceAccessKind.DenyCors);

				// The viewer fetches the model (and glTF side files) from this second host.
				core.SetVirtualHostNameToFolderMapping(ModelHost, folder, CoreWebView2HostResourceAccessKind.Allow);

				var theme = ActualTheme == ElementTheme.Light ? "light" : "dark";
				WebViewControl.Source = new Uri($"https://{ViewerHost}/index.html?theme={theme}&file={Uri.EscapeDataString(System.IO.Path.GetFileName(path))}");
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "The 3D preview could not start.");
			}
		}

		private void Model3DPreview_Unloaded(object sender, RoutedEventArgs e)
		{
			Unloaded -= Model3DPreview_Unloaded;
			ViewModel.PreviewControlBase_Unloaded(sender, e);
			WebViewControl.Close();
		}
	}
}
