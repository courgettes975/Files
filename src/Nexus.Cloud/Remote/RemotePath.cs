// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Cloud.Remote;

/// <summary>
/// Absolute remote paths: "/" separators, no trailing "/" except for the root.
/// </summary>
public static class RemotePath
{
	public const string Root = "/";

	public static string Normalize(string? path)
	{
		if (string.IsNullOrWhiteSpace(path))
			return Root;

		var parts = new List<string>();
		foreach (var part in path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries))
		{
			if (part == ".")
				continue;

			if (part == "..")
			{
				if (parts.Count > 0)
					parts.RemoveAt(parts.Count - 1);
				continue;
			}

			parts.Add(part);
		}

		return Root + string.Join('/', parts);
	}

	public static string Combine(string folder, string name)
		=> Normalize(Normalize(folder).TrimEnd('/') + "/" + name);

	/// <summary>Returns the parent folder, or null for the root.</summary>
	public static string? GetParent(string path)
	{
		var normalized = Normalize(path);
		if (normalized == Root)
			return null;

		var index = normalized.LastIndexOf('/');
		return index <= 0 ? Root : normalized[..index];
	}

	public static string GetName(string path)
	{
		var normalized = Normalize(path);
		return normalized == Root ? Root : normalized[(normalized.LastIndexOf('/') + 1)..];
	}

	/// <summary>True when <paramref name="name"/> can be used as one file or folder name on a server.</summary>
	public static bool IsValidName(string? name)
		=> !string.IsNullOrWhiteSpace(name) && name != "." && name != ".." && name.IndexOfAny(['/', '\\', '\0']) < 0;
}
