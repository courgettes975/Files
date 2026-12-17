// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Operations.Rename;

public enum RenameCase
{
	Keep,
	Lower,
	Upper,
	/// <summary>Each word starts with a capital.</summary>
	Title,
	/// <summary>Only the first letter is a capital.</summary>
	Sentence,
}

/// <summary>
/// How to build the new names. Steps run in this order: pattern, find and replace, case.
/// </summary>
public sealed record RenameOptions
{
	/// <summary>
	/// New name without extension. Tokens: {name}, {n} or {n:3} (counter, 3 digits), {date} or {date:yyyyMMdd}
	/// (date modified), {exif} or {exif:yyyy-MM-dd} (date taken, else date modified), {parent} (folder name).
	/// </summary>
	public string Pattern { get; init; } = "{name}";

	public string Find { get; init; } = string.Empty;

	public string Replace { get; init; } = string.Empty;

	public bool UseRegex { get; init; }

	public bool MatchCase { get; init; }

	public RenameCase Case { get; init; }

	public bool LowerCaseExtension { get; init; }

	public int CounterStart { get; init; } = 1;

	public int CounterStep { get; init; } = 1;
}
