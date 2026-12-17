// Copyright (c) NEXUS
// Licensed under the MIT License.

using Nexus.Operations.Rename;

namespace Files.App.ViewModels.BulkRename
{
	/// <summary>
	/// A line of the rename preview.
	/// </summary>
	public sealed class BulkRenameLine(RenamePreview preview)
	{
		public RenamePreview Preview { get; } = preview;

		public string OldName
			=> Preview.OldName;

		public string NewName
			=> Preview.NewName;

		public bool IsProblem
			=> Preview.Status is RenameStatus.Invalid or RenameStatus.Duplicate or RenameStatus.Exists;

		public double NewNameOpacity
			=> Preview.Status == RenameStatus.Unchanged ? 0.5 : 1;

		public string StatusText
			=> Preview.Status switch
			{
				RenameStatus.Invalid => Strings.BulkRenameInvalid.GetLocalizedResource(),
				RenameStatus.Duplicate => Strings.BulkRenameDuplicate.GetLocalizedResource(),
				RenameStatus.Exists => Strings.BulkRenameExists.GetLocalizedResource(),
				_ => string.Empty,
			};
	}
}
