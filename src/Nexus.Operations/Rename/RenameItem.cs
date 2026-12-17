// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Operations.Rename;

public enum RenameStatus
{
	/// <summary>The name does not change.</summary>
	Unchanged,
	Ready,
	/// <summary>The new name is empty or has characters Windows refuses.</summary>
	Invalid,
	/// <summary>Two items would get the same name.</summary>
	Duplicate,
	/// <summary>Another file, not renamed, already has this name.</summary>
	Exists,
}

/// <summary>A file or folder to rename, and the name it would get.</summary>
public sealed record RenamePreview(string OldPath, string NewName, RenameStatus Status, string? Error = null)
{
	public string OldName
		=> Path.GetFileName(OldPath);

	public string NewPath
		=> Path.Combine(Path.GetDirectoryName(OldPath) ?? string.Empty, NewName);

	public bool IsChange
		=> Status == RenameStatus.Ready;
}

/// <summary>One rename that was done, to undo it.</summary>
public sealed record RenameStep(string From, string To);
