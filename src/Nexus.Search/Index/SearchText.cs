// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Globalization;
using System.Text;

namespace Nexus.Search.Index;

/// <summary>
/// Text comparison used by the instant search: lower case, without accents.
/// </summary>
public static class SearchText
{
	public static string Fold(string text)
	{
		var allPlain = true;
		foreach (var c in text)
		{
			if (c > 127 || char.IsUpper(c))
			{
				allPlain = false;
				break;
			}
		}

		if (allPlain)
			return text;

		var decomposed = text.Normalize(NormalizationForm.FormD);
		var builder = new StringBuilder(decomposed.Length);
		foreach (var c in decomposed)
		{
			if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
				builder.Append(char.ToLowerInvariant(c));
		}

		return builder.ToString().Normalize(NormalizationForm.FormC);
	}
}
