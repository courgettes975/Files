// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Operations.Space
{
	/// <summary>A folder or a file of a disk space scan.</summary>
	public sealed class SpaceNode
	{
		private readonly List<SpaceNode> _children = [];

		internal SpaceNode(string path, string name, bool isFolder, SpaceNode? parent)
		{
			Path = path;
			Name = name;
			IsFolder = isFolder;
			Parent = parent;
		}

		public string Path { get; }

		public string Name { get; }

		public bool IsFolder { get; }

		public SpaceNode? Parent { get; }

		/// <summary>Size of the file, or of everything under the folder, in bytes.</summary>
		public long Size { get; internal set; }

		/// <summary>Number of files under the folder (1 for a file).</summary>
		public long FileCount { get; internal set; }

		/// <summary>Sub-folders and files that could not be read.</summary>
		public int Errors { get; internal set; }

		/// <summary>Largest first.</summary>
		public IReadOnlyList<SpaceNode> Children
			=> _children;

		internal void Add(SpaceNode child)
			=> _children.Add(child);

		internal void Sort()
			=> _children.Sort((a, b) => b.Size.CompareTo(a.Size));
	}

	/// <summary>Progress of a scan.</summary>
	public readonly record struct ScanProgress(long Files, long Bytes, string CurrentFolder);
}
