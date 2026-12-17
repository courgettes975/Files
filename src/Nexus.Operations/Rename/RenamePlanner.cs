// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Nexus.Operations.Rename;

/// <summary>
/// Computes the new names of a list of files and folders, and checks them before anything is renamed.
/// </summary>
public static partial class RenamePlanner
{
	private const string DefaultDateFormat = "yyyy-MM-dd";
	private static readonly char[] InvalidChars = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];
	private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
	{
		"CON", "PRN", "AUX", "NUL",
		"COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
		"LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
	};

	/// <param name="paths">Items in the order the counter follows.</param>
	/// <param name="dateTaken">Reads the date a photo was taken; null when unknown.</param>
	/// <exception cref="ArgumentException">The search text is not a valid regular expression.</exception>
	public static IReadOnlyList<RenamePreview> Plan(IReadOnlyList<string> paths, RenameOptions options, Func<string, DateTime?>? dateTaken = null)
	{
		var regex = BuildRegex(options);
		var names = new List<string>(paths.Count);
		var counter = options.CounterStart;
		foreach (var path in paths)
		{
			names.Add(BuildName(path, options, regex, counter, dateTaken));
			counter += options.CounterStep;
		}

		// Folders where several items end with the same name.
		var renamedPaths = new HashSet<string>(paths.Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);
		var targets = paths
			.Select((path, i) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)) ?? string.Empty, names[i]))
			.GroupBy(target => target, StringComparer.OrdinalIgnoreCase)
			.Where(group => group.Count() > 1)
			.Select(group => group.Key)
			.ToHashSet(StringComparer.OrdinalIgnoreCase);

		var result = new List<RenamePreview>(paths.Count);
		for (var i = 0; i < paths.Count; i++)
		{
			var oldPath = Path.GetFullPath(paths[i]);
			var newName = names[i];
			var newPath = Path.Combine(Path.GetDirectoryName(oldPath) ?? string.Empty, newName);

			RenameStatus status;
			if (string.Equals(Path.GetFileName(oldPath), newName, StringComparison.Ordinal))
				status = RenameStatus.Unchanged;
			else if (!IsValidName(newName))
				status = RenameStatus.Invalid;
			else if (targets.Contains(newPath))
				status = RenameStatus.Duplicate;
			else if (!renamedPaths.Contains(newPath) && (File.Exists(newPath) || Directory.Exists(newPath)))
				status = RenameStatus.Exists;
			else
				status = RenameStatus.Ready;

			result.Add(new RenamePreview(oldPath, newName, status));
		}

		return result;
	}

	public static bool IsValidName(string name)
	{
		if (string.IsNullOrWhiteSpace(name) || name.EndsWith('.') || name.EndsWith(' ') || name.Length > 255)
			return false;

		if (name.IndexOfAny(InvalidChars) >= 0 || name.Any(c => c < 32))
			return false;

		var stem = name.Split('.')[0].TrimEnd();
		return !ReservedNames.Contains(stem);
	}

	private static Regex? BuildRegex(RenameOptions options)
	{
		if (string.IsNullOrEmpty(options.Find))
			return null;

		var pattern = options.UseRegex ? options.Find : Regex.Escape(options.Find);
		var regexOptions = RegexOptions.CultureInvariant | (options.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase);
		return new Regex(pattern, regexOptions, TimeSpan.FromSeconds(1));
	}

	private static string BuildName(string path, RenameOptions options, Regex? regex, int counter, Func<string, DateTime?>? dateTaken)
	{
		var fullPath = Path.GetFullPath(path);
		var isDirectory = Directory.Exists(fullPath);
		var oldName = Path.GetFileName(fullPath);
		var extension = isDirectory ? string.Empty : Path.GetExtension(oldName);
		var stem = isDirectory ? oldName : Path.GetFileNameWithoutExtension(oldName);

		var name = TokenRegex().Replace(string.IsNullOrEmpty(options.Pattern) ? "{name}" : options.Pattern, match =>
		{
			var token = match.Groups["token"].Value.ToLowerInvariant();
			var argument = match.Groups["arg"].Success ? match.Groups["arg"].Value : null;
			return token switch
			{
				"name" => stem,
				"n" => counter.ToString(CultureInfo.InvariantCulture).PadLeft(ParseDigits(argument), '0'),
				"date" => Modified(fullPath).ToString(argument ?? DefaultDateFormat, CultureInfo.InvariantCulture),
				"exif" => (dateTaken?.Invoke(fullPath) ?? Modified(fullPath)).ToString(argument ?? DefaultDateFormat, CultureInfo.InvariantCulture),
				"parent" => Path.GetFileName(Path.GetDirectoryName(fullPath)) ?? string.Empty,
				_ => match.Value,
			};
		});

		if (regex is not null)
			name = regex.Replace(name, options.UseRegex ? options.Replace : options.Replace.Replace("$", "$$", StringComparison.Ordinal));

		name = ChangeCase(name, options.Case);
		if (options.LowerCaseExtension)
			extension = extension.ToLowerInvariant();

		return name.Trim() + extension;
	}

	private static int ParseDigits(string? argument)
		=> int.TryParse(argument, NumberStyles.Integer, CultureInfo.InvariantCulture, out var digits) ? Math.Clamp(digits, 1, 9) : 1;

	private static DateTime Modified(string path)
		=> Directory.Exists(path) ? Directory.GetLastWriteTime(path) : File.GetLastWriteTime(path);

	private static string ChangeCase(string name, RenameCase mode)
	{
		switch (mode)
		{
			case RenameCase.Lower:
				return name.ToLower(CultureInfo.CurrentCulture);
			case RenameCase.Upper:
				return name.ToUpper(CultureInfo.CurrentCulture);
			case RenameCase.Title:
				return CultureInfo.CurrentCulture.TextInfo.ToTitleCase(name.ToLower(CultureInfo.CurrentCulture));
			case RenameCase.Sentence:
				var lower = name.ToLower(CultureInfo.CurrentCulture);
				var builder = new StringBuilder(lower);
				var first = lower.ToList().FindIndex(char.IsLetter);
				if (first >= 0)
					builder[first] = char.ToUpper(lower[first], CultureInfo.CurrentCulture);
				return builder.ToString();
			default:
				return name;
		}
	}

	[GeneratedRegex(@"\{(?<token>name|n|date|exif|parent)(?::(?<arg>[^}]+))?\}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
	private static partial Regex TokenRegex();
}
