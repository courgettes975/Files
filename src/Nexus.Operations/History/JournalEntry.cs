// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Text.Json.Serialization;

namespace Nexus.Operations.History
{
	/// <summary>Kind of a file operation recorded in the journal.</summary>
	[JsonConverter(typeof(JsonStringEnumConverter<JournalKind>))]
	public enum JournalKind
	{
		Create,
		CreateLink,
		Rename,
		Copy,
		Move,
		Extract,
		Recycle,
		Restore,
		Delete,
	}

	/// <summary>Whether an operation of the journal can still be undone.</summary>
	public enum UndoAvailability
	{
		Available,
		AlreadyUndone,
		NotUndoable,
		ItemsMissing,
		PathTaken,
	}

	/// <summary>A file or folder of a journal entry.</summary>
	public sealed record JournalItem(string Path, bool IsFolder);

	/// <summary>One file operation done in NEXUS.</summary>
	public sealed record JournalEntry
	{
		public Guid Id { get; init; } = Guid.NewGuid();

		public DateTime TimeUtc { get; init; } = DateTime.UtcNow;

		public JournalKind Kind { get; init; }

		public IReadOnlyList<JournalItem> Sources { get; init; } = [];

		public IReadOnlyList<JournalItem> Destinations { get; init; } = [];

		public DateTime? UndoneUtc { get; init; }

		[JsonIgnore]
		public bool IsUndone
			=> UndoneUtc is not null;

		/// <summary>The items an undo acts on, and the paths it gives back.</summary>
		[JsonIgnore]
		public IReadOnlyList<JournalItem> CreatedItems
			=> Kind switch
			{
				JournalKind.Create => Sources,
				_ => Destinations,
			};
	}

	[JsonSerializable(typeof(JournalEntry))]
	[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
	internal sealed partial class JournalJsonContext : JsonSerializerContext
	{
	}
}
