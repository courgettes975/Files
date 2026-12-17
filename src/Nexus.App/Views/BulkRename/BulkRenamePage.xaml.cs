// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.ViewModels.BulkRename;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Files.App.Views.BulkRename
{
	/// <summary>
	/// Content of the NEXUS bulk rename window.
	/// </summary>
	public sealed partial class BulkRenamePage : Page
	{
		public BulkRenameViewModel ViewModel { get; } = new();

		public FrameworkElement TitleBarElement
			=> WindowTitleBar;

		public BulkRenamePage()
		{
			InitializeComponent();
			Loaded += (_, _) => PatternBox.Focus(FocusState.Programmatic);
		}

		private void Apply_Click(object sender, RoutedEventArgs e)
			=> ViewModel.ApplyCommand.Execute(null);

		private void Undo_Click(object sender, RoutedEventArgs e)
			=> ViewModel.UndoCommand.Execute(null);
	}
}
