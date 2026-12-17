// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Files.App.Actions
{
	[GeneratedRichCommand]
	internal sealed partial class MoveToOtherPaneAction : BaseTransferToOtherPaneAction
	{
		public override string Label
			=> Strings.MoveToOtherPane.GetLocalizedResource();

		public override string Description
			=> Strings.MoveToOtherPaneDescription.GetLocalizedResource();

		public override RichGlyph Glyph
			=> new(themedIconStyle: "App.ThemedIcons.Cut");

		public override HotKey HotKey
			=> new(Keys.F6, KeyModifiers.Shift);

		protected override Task<ReturnResult> TransferAsync(IFilesystemHelpers helpers, IReadOnlyList<IStorageItemWithPath> items, IEnumerable<string> destinations)
			=> helpers.MoveItemsAsync(items, destinations, true, true);
	}
}
