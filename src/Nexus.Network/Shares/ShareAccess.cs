// Copyright (c) NEXUS
// Licensed under the MIT License.

using Nexus.Network.Protocol;
using Nexus.Network.Transfer;

namespace Nexus.Network.Shares;

/// <summary>
/// Reads a shared folder for a peer, without ever leaving it.
/// </summary>
public static class ShareAccess
{
	/// <summary>Files whose name ends with this are partial downloads and are never listed.</summary>
	public const string PartialExtension = ".nexuspart";

	/// <summary>
	/// Resolves <paramref name="relativePath"/> ("" for the root) inside <paramref name="root"/>.
	/// Returns null if the path is unsafe or goes through a link, which could lead outside the share.
	/// </summary>
	public static string? Resolve(string root, string? relativePath)
	{
		var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
		if (string.IsNullOrEmpty(relativePath))
			return fullRoot;

		string fullPath;
		try
		{
			fullPath = TransferPaths.Resolve(fullRoot, relativePath);
		}
		catch (InvalidDataException)
		{
			return null;
		}

		// Every existing level below the root must be a plain folder or file
		var current = fullRoot;
		foreach (var segment in relativePath.Split('/'))
		{
			current = Path.Combine(current, segment);
			var info = new FileInfo(current);
			if (info.Exists || Directory.Exists(current))
			{
				if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
					return null;
			}
		}

		return fullPath;
	}

	/// <summary>
	/// Lists a folder: its direct children, or every file below it when <paramref name="recursive"/> is true.
	/// Links, partial downloads and unreadable folders are left out.
	/// </summary>
	public static IEnumerable<ShareEntry> List(string folder, bool recursive)
	{
		var pending = new Stack<string>();
		pending.Push(folder);
		var prefixLength = Path.TrimEndingDirectorySeparator(folder).Length + 1;

		while (pending.Count > 0)
		{
			var current = pending.Pop();
			IEnumerable<FileSystemInfo> children;
			try
			{
				children = new DirectoryInfo(current).EnumerateFileSystemInfos().ToList();
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
			{
				continue;
			}

			foreach (var child in children)
			{
				if ((child.Attributes & FileAttributes.ReparsePoint) != 0)
					continue;

				var relative = child.FullName[prefixLength..].Replace(Path.DirectorySeparatorChar, '/');
				if (child is DirectoryInfo)
				{
					if (recursive)
						pending.Push(child.FullName);
					else
						yield return new ShareEntry { RelativePath = relative, IsFolder = true, Modified = ToUnix(child.LastWriteTimeUtc) };
				}
				else if (child is FileInfo file && !file.Name.EndsWith(PartialExtension, StringComparison.OrdinalIgnoreCase))
				{
					yield return new ShareEntry { RelativePath = relative, Length = file.Length, Modified = ToUnix(file.LastWriteTimeUtc) };
				}
			}
		}
	}

	public static long ToUnix(DateTime utc)
		=> new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

	/// <summary>Converts a time sent by a peer, clamped to the range Windows file times accept.</summary>
	public static DateTime FromUnix(long milliseconds)
		=> DateTimeOffset.FromUnixTimeMilliseconds(Math.Clamp(milliseconds, MinFileTime, MaxFileTime)).UtcDateTime;

	// 1601-01-01 and 9999-12-31, in Unix milliseconds
	private const long MinFileTime = -11_644_473_600_000;
	private const long MaxFileTime = 253_402_300_799_999;
}
