// Copyright (c) NEXUS
// Licensed under the MIT License.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Nexus.Automation.Rules
{
	/// <summary>
	/// Tells whether a file matches the conditions of a rule, and where the action puts it.
	/// </summary>
	public static class RuleMatcher
	{
		private static readonly (string Folder, string[] Extensions)[] TypeFolders =
		[
			("Images", [".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".heic", ".tif", ".tiff", ".svg", ".raw", ".cr2", ".nef"]),
			("Videos", [".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".m4v"]),
			("Musique", [".mp3", ".wav", ".flac", ".aac", ".ogg", ".m4a", ".wma"]),
			("PDF", [".pdf"]),
			("Documents", [".doc", ".docx", ".odt", ".rtf", ".txt", ".md"]),
			("Tableurs", [".xls", ".xlsx", ".ods", ".csv"]),
			("Presentations", [".ppt", ".pptx", ".odp"]),
			("Archives", [".zip", ".7z", ".rar", ".tar", ".gz", ".bz2", ".xz"]),
			("Programmes", [".exe", ".msi", ".msix", ".appx", ".bat", ".cmd", ".ps1"]),
			("CAO", [".dwg", ".dxf", ".rvt", ".rfa", ".ifc", ".skp", ".step", ".stp", ".stl"]),
		];

		/// <summary>Extensions of files that are still being written by a browser or a copy.</summary>
		private static readonly string[] PartialExtensions = [".crdownload", ".part", ".partial", ".download", ".tmp", ".nexuspart"];

		public static bool Matches(AutomationRule rule, FileInfo file, DateTime nowUtc)
		{
			if (!file.Exists || PartialExtensions.Contains(file.Extension, StringComparer.OrdinalIgnoreCase) || file.Name.StartsWith("~$", StringComparison.Ordinal))
				return false;

			if ((file.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0)
				return false;

			if (!IsInScope(rule, file.FullName))
				return false;

			if (rule.MinSize > 0 && file.Length < rule.MinSize)
				return false;

			if (rule.OlderThanDays > 0 && nowUtc - file.LastWriteTimeUtc < TimeSpan.FromDays(rule.OlderThanDays))
				return false;

			if (rule.Action == RuleAction.Rename && IsAlreadyRenamed(rule.RenamePattern, file))
				return false;

			var patterns = rule.Patterns.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
			return patterns.Length == 0 || patterns.Any(pattern => WildcardMatch(pattern, file.Name));
		}

		/// <summary>
		/// Tells whether a path is one the rule watches: inside the folder (or directly in it),
		/// and not inside a folder the rule itself fills, so that a file is never handled twice.
		/// </summary>
		public static bool IsInScope(AutomationRule rule, string path)
		{
			var folder = Path.GetFullPath(rule.Folder);
			var parent = Path.GetDirectoryName(Path.GetFullPath(path));
			if (parent is null)
				return false;

			var inFolder = rule.IncludeSubfolders ? IsSameOrInside(parent, folder) : string.Equals(parent, Path.TrimEndingDirectorySeparator(folder), StringComparison.OrdinalIgnoreCase);
			if (!inFolder)
				return false;

			var target = TargetRoot(rule);
			return rule.Action switch
			{
				RuleAction.Move or RuleAction.Copy => !IsSameOrInside(parent, target),
				RuleAction.SortByDate or RuleAction.SortByType => string.Equals(parent, Path.TrimEndingDirectorySeparator(target), StringComparison.OrdinalIgnoreCase) || !IsSameOrInside(parent, target),
				_ => true,
			};
		}

		/// <summary>The folder the action puts files in.</summary>
		public static string TargetRoot(AutomationRule rule)
			=> Path.TrimEndingDirectorySeparator(Path.GetFullPath(string.IsNullOrWhiteSpace(rule.Destination) ? rule.Folder : rule.Destination));

		/// <summary>The path the action wants for the file, before avoiding existing names. Null for Recycle.</summary>
		public static string? PlannedTarget(AutomationRule rule, FileInfo file, DateTime nowUtc)
			=> rule.Action switch
			{
				RuleAction.Move or RuleAction.Copy => Path.Combine(TargetRoot(rule), file.Name),
				RuleAction.Rename => Path.Combine(file.DirectoryName!, RenameOf(rule.RenamePattern, file, nowUtc)),
				RuleAction.SortByDate => Path.Combine(TargetRoot(rule), DateFolder(rule.DateFolderFormat, file.LastWriteTime), file.Name),
				RuleAction.SortByType => Path.Combine(TargetRoot(rule), TypeFolderOf(file.Extension), file.Name),
				_ => null,
			};

		public static string TypeFolderOf(string extension)
		{
			foreach (var (folder, extensions) in TypeFolders)
			{
				if (extensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
					return folder;
			}

			return extension.Length > 1 ? extension[1..].ToUpperInvariant() : "Autres";
		}

		public static string RenameOf(string pattern, FileInfo file, DateTime nowUtc)
		{
			var name = Path.GetFileNameWithoutExtension(file.Name);
			var result = Regex.Replace(pattern, @"\{(name|ext|date|today)(?::([^}]*))?\}", match =>
			{
				var format = match.Groups[2].Success ? match.Groups[2].Value : "yyyy-MM-dd";
				return match.Groups[1].Value switch
				{
					"name" => name,
					"ext" => file.Extension.TrimStart('.'),
					"date" => file.LastWriteTime.ToString(format),
					_ => nowUtc.ToLocalTime().ToString(format),
				};
			}, RegexOptions.None, TimeSpan.FromSeconds(1));

			result = string.Concat(result.Split(Path.GetInvalidFileNameChars())).Trim().TrimEnd('.');
			if (result.Length == 0)
				result = name;

			return pattern.Contains("{ext", StringComparison.Ordinal) ? result : result + file.Extension;
		}

		/// <summary>
		/// Tells whether a file name already has the shape the rename pattern gives,
		/// so that a renamed file is not renamed again.
		/// </summary>
		public static bool IsAlreadyRenamed(string pattern, FileInfo file)
		{
			var builder = new System.Text.StringBuilder("^");
			var position = 0;
			foreach (Match token in Regex.Matches(pattern, @"\{(name|ext|date|today)(?::([^}]*))?\}", RegexOptions.None, TimeSpan.FromSeconds(1)))
			{
				builder.Append(Regex.Escape(pattern[position..token.Index]));
				switch (token.Groups[1].Value)
				{
					case "name":
						builder.Append(".+");
						break;
					case "ext":
						builder.Append("[^.]+");
						break;
					default:
						var format = token.Groups[2].Success ? token.Groups[2].Value : "yyyy-MM-dd";
						foreach (var c in format)
							builder.Append("yMdHhmsf".Contains(c) ? "\\d" : Regex.Escape(c.ToString()));
						break;
				}

				position = token.Index + token.Length;
			}

			builder.Append(Regex.Escape(pattern[position..]));
			if (!pattern.Contains("{ext", StringComparison.Ordinal))
				builder.Append(Regex.Escape(file.Extension));

			builder.Append('$');
			return Regex.IsMatch(file.Name, builder.ToString(), RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
		}

		public static bool WildcardMatch(string pattern, string name)
		{
			var regex = "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
			return Regex.IsMatch(name, regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
		}

		/// <summary>The path, or "name (2).ext", "name (3).ext"... if it is taken.</summary>
		public static string UniquePath(string path)
		{
			if (!File.Exists(path) && !Directory.Exists(path))
				return path;

			var folder = Path.GetDirectoryName(path)!;
			var name = Path.GetFileNameWithoutExtension(path);
			var extension = Path.GetExtension(path);
			for (var i = 2; ; i++)
			{
				var candidate = Path.Combine(folder, $"{name} ({i}){extension}");
				if (!File.Exists(candidate) && !Directory.Exists(candidate))
					return candidate;
			}
		}

		private static bool IsSameOrInside(string path, string folder)
		{
			var a = Path.TrimEndingDirectorySeparator(path);
			var b = Path.TrimEndingDirectorySeparator(folder);
			return string.Equals(a, b, StringComparison.OrdinalIgnoreCase)
				|| a.StartsWith(b + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
		}

		/// <summary>Sub-folders for a date: each part of "yyyy\\MM" is formatted on its own.</summary>
		public static string DateFolder(string format, DateTime date)
			=> string.Join(Path.DirectorySeparatorChar, format
				.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries)
				.Select(part => date.ToString(part.Length == 1 ? "%" + part : part, System.Globalization.CultureInfo.CurrentCulture))
				.Select(part => string.Concat(part.Split(Path.GetInvalidFileNameChars())))
				.Where(part => part.Length > 0));
	}
}
