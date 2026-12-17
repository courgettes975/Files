// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Files.App.Actions
{
	[GeneratedRichCommand]
	internal sealed partial class CopyToOtherPaneAction : BaseTransferToOtherPaneAction
	{
		public override string Label
			=> Strings.CopyToOtherPane.GetLocalizedResource();

		public override string Description
			=> Strings.CopyToOtherPaneDescription.GetLocalizedResource();

		public override RichGlyph Glyph
			=> new(themedIconStyle: "App.ThemedIcons.Copy");

		public override HotKey HotKey
			=> new(Keys.F5, KeyModifiers.Shift);

		protected override Task<ReturnResult> TransferAsync(IFilesystemHelpers helpers, IReadOnlyList<IStorageItemWithPath> items, IEnumerable<string> destinations)
			=> helpers.CopyItemsAsync(items, destinations, true, true);
	}
}
