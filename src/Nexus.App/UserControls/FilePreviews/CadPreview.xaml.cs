// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.ViewModels.Previews;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Files.App.UserControls.FilePreviews
{
	public sealed partial class CadPreview : UserControl
	{
		public CadPreview(CadPreviewViewModel model)
		{
			ViewModel = model;
			InitializeComponent();
			Unloaded += CadPreview_Unloaded;
		}

		public CadPreviewViewModel ViewModel { get; }

		private void CadPreview_Unloaded(object sender, RoutedEventArgs e)
		{
			Unloaded -= CadPreview_Unloaded;
			ViewModel.PreviewControlBase_Unloaded(sender, e);
		}
	}
}
