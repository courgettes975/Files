// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Globalization;
using System.IO;
using System.Text;

namespace Nexus.Preview.Cad;

/// <summary>One building storey of an IFC model.</summary>
public sealed record IfcStorey(string Name, double? Elevation);

/// <summary>What an IFC (STEP) file contains, read without building geometry.</summary>
public sealed record IfcSummary(
	string Schema,
	string Application,
	string Author,
	string ProjectName,
	string SiteName,
	string BuildingName,
	IReadOnlyList<IfcStorey> Storeys,
	IReadOnlyList<KeyValuePair<string, int>> Elements,
	int EntityCount)
{
	// Building elements worth counting, with their usual IFC spelling.
	private static readonly Dictionary<string, string> ElementNames = new(StringComparer.Ordinal)
	{
		["IFCWALL"] = "IfcWall",
		["IFCWALLSTANDARDCASE"] = "IfcWall",
		["IFCCURTAINWALL"] = "IfcCurtainWall",
		["IFCSLAB"] = "IfcSlab",
		["IFCROOF"] = "IfcRoof",
		["IFCDOOR"] = "IfcDoor",
		["IFCWINDOW"] = "IfcWindow",
		["IFCCOLUMN"] = "IfcColumn",
		["IFCBEAM"] = "IfcBeam",
		["IFCMEMBER"] = "IfcMember",
		["IFCPLATE"] = "IfcPlate",
		["IFCSTAIR"] = "IfcStair",
		["IFCRAMP"] = "IfcRamp",
		["IFCRAILING"] = "IfcRailing",
		["IFCCOVERING"] = "IfcCovering",
		["IFCFOOTING"] = "IfcFooting",
		["IFCPILE"] = "IfcPile",
		["IFCSPACE"] = "IfcSpace",
		["IFCFURNISHINGELEMENT"] = "IfcFurnishingElement",
		["IFCFURNITURE"] = "IfcFurniture",
		["IFCBUILDINGELEMENTPROXY"] = "IfcBuildingElementProxy",
		["IFCFLOWTERMINAL"] = "IfcFlowTerminal",
		["IFCFLOWSEGMENT"] = "IfcFlowSegment",
		["IFCFLOWFITTING"] = "IfcFlowFitting",
		["IFCOPENINGELEMENT"] = "IfcOpeningElement",
	};

	private const int MaxStatementLength = 4 * 1024 * 1024;

	/// <summary>Reads the header and counts the entities; returns null when the file is not IFC.</summary>
	public static IfcSummary? Read(string path, CancellationToken cancellationToken = default)
	{
		using var reader = new StreamReader(path, Encoding.Latin1, detectEncodingFromByteOrderMarks: true);
		return Read(reader, cancellationToken);
	}

	public static IfcSummary? Read(TextReader reader, CancellationToken cancellationToken = default)
	{
		string schema = string.Empty, application = string.Empty, author = string.Empty;
		string project = string.Empty, site = string.Empty, building = string.Empty;
		var storeys = new List<IfcStorey>();
		var counts = new Dictionary<string, int>(StringComparer.Ordinal);
		var entities = 0;
		var isStep = false;
		var statement = new StringBuilder();

		string? line;
		var lineNumber = 0;
		while ((line = reader.ReadLine()) is not null)
		{
			if (++lineNumber % 4096 == 0)
				cancellationToken.ThrowIfCancellationRequested();

			if (!isStep)
			{
				if (line.Trim().Length == 0)
					continue;
				if (!line.TrimStart().StartsWith("ISO-10303-21", StringComparison.Ordinal))
					return null;
				isStep = true;
				continue;
			}

			statement.Append(line);
			if (!line.TrimEnd().EndsWith(';'))
			{
				// A statement this long is not real IFC: drop it instead of filling memory
				if (statement.Length > MaxStatementLength)
					statement.Clear();

				continue;
			}

			var text = statement.ToString().Trim();
			statement.Clear();

			if (text.StartsWith('#'))
			{
				entities++;
				var equals = text.IndexOf('=');
				var open = text.IndexOf('(', equals + 1);
				if (equals < 0 || open < 0)
					continue;

				var type = text[(equals + 1)..open].Trim().ToUpperInvariant();
				if (ElementNames.TryGetValue(type, out var name))
					counts[name] = counts.GetValueOrDefault(name) + 1;

				switch (type)
				{
					case "IFCPROJECT" when project.Length == 0:
						project = Argument(text, open, 2);
						break;
					case "IFCSITE" when site.Length == 0:
						site = Argument(text, open, 2);
						break;
					case "IFCBUILDING" when building.Length == 0:
						building = Argument(text, open, 2);
						break;
					case "IFCBUILDINGSTOREY":
						var elevation = double.TryParse(Argument(text, open, 9), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : (double?)null;
						storeys.Add(new(Argument(text, open, 2), elevation));
						break;
				}
			}
			else if (text.StartsWith("FILE_SCHEMA", StringComparison.Ordinal))
			{
				schema = FirstString(text);
			}
			else if (text.StartsWith("FILE_NAME", StringComparison.Ordinal))
			{
				var open = text.IndexOf('(');
				author = FirstString(Argument(text, open, 2, raw: true));
				application = Argument(text, open, 5);
				if (application.Length == 0)
					application = Argument(text, open, 4);
			}
		}

		if (!isStep)
			return null;

		return new(schema, application, author, project, site, building,
			storeys.OrderBy(s => s.Elevation ?? double.MaxValue).ToList(),
			counts.OrderByDescending(c => c.Value).ThenBy(c => c.Key, StringComparer.Ordinal).ToList(),
			entities);
	}

	/// <summary>Top level argument <paramref name="index"/> of the list opened at <paramref name="open"/>, decoded when it is a string.</summary>
	private static string Argument(string text, int open, int index, bool raw = false)
	{
		var depth = 0;
		var current = 0;
		var start = open + 1;
		var inString = false;
		for (var i = open + 1; i < text.Length; i++)
		{
			var c = text[i];
			if (inString)
			{
				if (c == '\'')
				{
					if (i + 1 < text.Length && text[i + 1] == '\'')
						i++;
					else
						inString = false;
				}

				continue;
			}

			switch (c)
			{
				case '\'':
					inString = true;
					break;
				case '(':
					depth++;
					break;
				case ')' when depth > 0:
					depth--;
					break;
				case ')':
				case ',' when depth == 0:
					if (current == index)
					{
						var value = text[start..i].Trim();
						return raw ? value : Decode(value);
					}

					if (c == ')')
						return string.Empty;
					current++;
					start = i + 1;
					break;
			}
		}

		return string.Empty;
	}

	private static string FirstString(string text)
	{
		var start = text.IndexOf('\'');
		if (start < 0)
			return string.Empty;

		for (var i = start + 1; i < text.Length; i++)
		{
			if (text[i] != '\'')
				continue;
			if (i + 1 < text.Length && text[i + 1] == '\'')
			{
				i++;
				continue;
			}

			return Decode(text[start..(i + 1)]);
		}

		return string.Empty;
	}

	/// <summary>Turns a STEP string ('...' with \X2\, \X\, \S\ escapes) into text; "$" and other values give an empty string or the value itself.</summary>
	internal static string Decode(string value)
	{
		if (value is "$" or "*")
			return string.Empty;
		if (value.Length < 2 || value[0] != '\'' || value[^1] != '\'')
			return value;

		var inner = value[1..^1].Replace("''", "'", StringComparison.Ordinal);
		var result = new StringBuilder(inner.Length);
		for (var i = 0; i < inner.Length; i++)
		{
			if (inner[i] == '\\' && i + 3 < inner.Length)
			{
				if (inner.AsSpan(i, 4).SequenceEqual(@"\X2\"))
				{
					var end = inner.IndexOf(@"\X0\", i + 4, StringComparison.Ordinal);
					if (end > 0)
					{
						for (var j = i + 4; j + 4 <= end; j += 4)
						{
							if (int.TryParse(inner.AsSpan(j, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
								result.Append((char)code);
						}

						i = end + 3;
						continue;
					}
				}
				else if (inner.AsSpan(i, 3).SequenceEqual(@"\X\") && i + 4 < inner.Length
					&& int.TryParse(inner.AsSpan(i + 3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var latin))
				{
					result.Append((char)latin);
					i += 4;
					continue;
				}
				else if (inner.AsSpan(i, 3).SequenceEqual(@"\S\"))
				{
					result.Append((char)(inner[i + 3] + 128));
					i += 3;
					continue;
				}
			}

			result.Append(inner[i]);
		}

		return result.ToString();
	}
}
