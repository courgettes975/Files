// Copyright (c) NEXUS
// Licensed under the MIT License.

using Nexus.Cloud.Remote;

namespace Files.App.Services.Remote
{
	/// <summary>
	/// A file or folder of the remote folder shown in the window.
	/// </summary>
	public sealed class RemoteEntryItem(RemoteEntry entry)
	{
		public RemoteEntry Entry { get; } = entry;

		public string Name
			=> Entry.Name;

		public string Glyph
			=> Entry.IsDirectory ? "\uE8B7" : "\uE8A5";

		public string SizeText
			=> Entry.IsDirectory || Entry.Size < 0 ? string.Empty : Entry.Size.ToSizeString();

		public string ModifiedText
			=> Entry.Modified?.LocalDateTime.ToString("g") ?? string.Empty;
	}
}
