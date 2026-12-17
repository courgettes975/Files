// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Views.Vault;

namespace Files.App.Actions
{
	[GeneratedRichCommand]
	internal sealed partial class OpenVaultAction : IAction
	{
		public string Label
			=> Strings.VaultTitle.GetLocalizedResource();

		public string Description
			=> Strings.OpenVaultDescription.GetLocalizedResource();

		public ActionCategory Category
			=> ActionCategory.Open;

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE72E");

		public Task ExecuteAsync(object? parameter = null)
		{
			VaultWindow.Show(null);
			return Task.CompletedTask;
		}
	}
}
