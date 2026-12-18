// Copyright (c) NEXUS
// Licensed under the MIT License.

using Nexus.Operations.Space;
using System.IO;

namespace Files.App.ViewModels.DiskSpace
{
	/// <summary>A folder or file shown in the space analysis.</summary>
	public sealed class SpaceItem(SpaceNode node, long parentSize)
	{
		public SpaceNode Node { get; } = node;

		public string Name
			=> Node.Name;

		public string SizeText
			=> Node.Size.ToSizeString();

		/// <summary>Share of the parent, from 0 to 100.</summary>
		public double Percent
			=> parentSize > 0 ? Node.Size * 100.0 / parentSize : 0;

		public string PercentText
			=> $"{Percent:0.#} %";

		public string Details
			=> Node.IsFolder ? string.Format(Strings.DiskSpaceFileCount.GetLocalizedResource(), Node.FileCount) : Path.GetDirectoryName(Node.Path) ?? string.Empty;

		public string Glyph
			=> Node.IsFolder ? "\uE8B7" : "\uE8A5";
	}

	/// <summary>A copy inside a group of duplicates.</summary>
	public sealed partial class DuplicateFileItem(DuplicateFile file) : ObservableObject
	{
		public DuplicateFile File { get; } = file;

		public string Name
			=> Path.GetFileName(File.Path);

		public string Folder
			=> Path.GetDirectoryName(File.Path) ?? string.Empty;

		public string DateText
			=> File.LastWriteUtc.ToLocalTime().ToString("g");

		private bool _IsSelected;
		public bool IsSelected
		{
			get => _IsSelected;
			set => SetProperty(ref _IsSelected, value);
		}
	}

	/// <summary>A group of files with the same content.</summary>
	public sealed class DuplicateGroupItem
	{
		public DuplicateGroupItem(DuplicateGroup group)
		{
			Group = group;
			Files = group.Files.Select(file => new DuplicateFileItem(file)).ToList();
		}

		public DuplicateGroup Group { get; }

		// Concrete List so WinRT can pass it to ItemsSource.
		public List<DuplicateFileItem> Files { get; }

		public string Title
			=> string.Format(Strings.DiskSpaceDuplicateTitle.GetLocalizedResource(), Files.Count, Group.Size.ToSizeString(), Group.Wasted.ToSizeString());
	}
}
