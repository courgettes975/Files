// Copyright (c) NEXUS
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Nexus.Automation.Rules
{
	/// <summary>What a rule does with a matching file.</summary>
	[JsonConverter(typeof(JsonStringEnumConverter<RuleAction>))]
	public enum RuleAction
	{
		/// <summary>Moves the file into <see cref="AutomationRule.Destination"/>.</summary>
		Move,

		/// <summary>Copies the file into <see cref="AutomationRule.Destination"/>.</summary>
		Copy,

		/// <summary>Renames the file in place with <see cref="AutomationRule.RenamePattern"/>.</summary>
		Rename,

		/// <summary>Moves the file into a sub-folder named after its date, for example 2026\12.</summary>
		SortByDate,

		/// <summary>Moves the file into a sub-folder named after its type, for example Images or PDF.</summary>
		SortByType,

		/// <summary>Sends the file to the recycle bin.</summary>
		Recycle,
	}

	/// <summary>
	/// A rule on a watched folder: files that match the conditions get the action.
	/// </summary>
	public sealed record AutomationRule
	{
		public string Id { get; init; } = Guid.NewGuid().ToString("N");

		public string Name { get; init; } = string.Empty;

		public bool Enabled { get; init; } = true;

		public string Folder { get; init; } = string.Empty;

		public bool IncludeSubfolders { get; init; }

		/// <summary>Name patterns separated by ";", for example "*.pdf;facture*". Empty matches every file.</summary>
		public string Patterns { get; init; } = string.Empty;

		/// <summary>Smallest size in bytes, or 0.</summary>
		public long MinSize { get; init; }

		/// <summary>Only files not changed for this many days, or 0.</summary>
		public int OlderThanDays { get; init; }

		public RuleAction Action { get; init; } = RuleAction.Move;

		/// <summary>Target folder of Move and Copy, and root folder of the sorts (the watched folder when empty).</summary>
		public string Destination { get; init; } = string.Empty;

		/// <summary>New name for Rename: {name}, {ext}, {date:yyyy-MM-dd} (last change), {today:yyyy-MM-dd}.</summary>
		public string RenamePattern { get; init; } = "{date:yyyy-MM-dd} {name}";

		/// <summary>Sub-folder format of SortByDate.</summary>
		public string DateFolderFormat { get; init; } = "yyyy\\MM";
	}

	/// <summary>One thing an automation did, or failed to do.</summary>
	public sealed record AutomationEvent(DateTime TimeUtc, string RuleName, RuleAction Action, string Source, string? Target, string? Error)
	{
		public bool Failed
			=> Error is not null;
	}

	[JsonSerializable(typeof(List<AutomationRule>))]
	[JsonSourceGenerationOptions(WriteIndented = true)]
	internal sealed partial class RuleJsonContext : JsonSerializerContext
	{
	}
}
