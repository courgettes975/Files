// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Sync.Compare;

public enum DiffKind
{
	Equal,
	Removed,
	Added,
}

/// <summary>One line of a diff. Line numbers start at 1; 0 when the line is not on that side.</summary>
public readonly record struct DiffLine(DiffKind Kind, int LeftNumber, int RightNumber, string Text);

/// <summary>A row of a side by side view: removed lines face the added lines that replace them.</summary>
public readonly record struct SideBySideRow(int LeftNumber, string? LeftText, DiffKind LeftKind, int RightNumber, string? RightText, DiffKind RightKind)
{
	public bool IsChange
		=> LeftKind != DiffKind.Equal || RightKind != DiffKind.Equal;
}

/// <summary>Line diff (Myers algorithm, O((N+M)D)).</summary>
public static class TextDiff
{
	/// <summary>Above this many differing lines the diff stops looking for a minimal script.</summary>
	public const int MaxEditDistance = 20000;

	public static IReadOnlyList<DiffLine> Compute(IReadOnlyList<string> left, IReadOnlyList<string> right, bool ignoreWhitespace = false)
	{
		ArgumentNullException.ThrowIfNull(left);
		ArgumentNullException.ThrowIfNull(right);

		var comparer = ignoreWhitespace ? WhitespaceInsensitive.Instance : (IEqualityComparer<string>)StringComparer.Ordinal;

		// Common prefix and suffix are cheap and make most real diffs small.
		var start = 0;
		while (start < left.Count && start < right.Count && comparer.Equals(left[start], right[start]))
			start++;

		var endLeft = left.Count;
		var endRight = right.Count;
		while (endLeft > start && endRight > start && comparer.Equals(left[endLeft - 1], right[endRight - 1]))
		{
			endLeft--;
			endRight--;
		}

		var result = new List<DiffLine>(Math.Max(left.Count, right.Count));
		for (var i = 0; i < start; i++)
			result.Add(new(DiffKind.Equal, i + 1, i + 1, left[i]));

		Middle(left, start, endLeft, right, start, endRight, comparer, result);

		for (int i = endLeft, j = endRight; i < left.Count; i++, j++)
			result.Add(new(DiffKind.Equal, i + 1, j + 1, left[i]));

		return result;
	}

	/// <summary>Pairs each block of removed lines with the block of added lines that follows it.</summary>
	public static IReadOnlyList<SideBySideRow> ToSideBySide(IReadOnlyList<DiffLine> diff)
	{
		var rows = new List<SideBySideRow>(diff.Count);
		var removed = new List<DiffLine>();
		var added = new List<DiffLine>();

		void Flush()
		{
			for (var i = 0; i < Math.Max(removed.Count, added.Count); i++)
			{
				DiffLine? l = i < removed.Count ? removed[i] : null;
				DiffLine? r = i < added.Count ? added[i] : null;
				rows.Add(new(l?.LeftNumber ?? 0, l?.Text, l is null ? DiffKind.Equal : DiffKind.Removed, r?.RightNumber ?? 0, r?.Text, r is null ? DiffKind.Equal : DiffKind.Added));
			}

			removed.Clear();
			added.Clear();
		}

		foreach (var line in diff)
		{
			switch (line.Kind)
			{
				case DiffKind.Removed:
					if (added.Count > 0)
						Flush();
					removed.Add(line);
					break;
				case DiffKind.Added:
					added.Add(line);
					break;
				default:
					Flush();
					rows.Add(new(line.LeftNumber, line.Text, DiffKind.Equal, line.RightNumber, line.Text, DiffKind.Equal));
					break;
			}
		}

		Flush();
		return rows;
	}

	/// <summary>Splits text into lines (\r\n, \n or \r).</summary>
	public static string[] SplitLines(string text)
		=> text.Length == 0 ? [] : text.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');

	private static void Middle(IReadOnlyList<string> a, int a0, int a1, IReadOnlyList<string> b, int b0, int b1, IEqualityComparer<string> comparer, List<DiffLine> output)
	{
		int n = a1 - a0, m = b1 - b0;
		if (n == 0 || m == 0)
		{
			Emit(a, a0, a1, b, b0, b1, output);
			return;
		}

		// Forward Myers with a trace of V arrays to rebuild the path.
		var max = Math.Min(n + m, MaxEditDistance);
		var offset = max + 1;
		var v = new int[2 * max + 3];
		var trace = new List<int[]>();
		var found = -1;
		for (var d = 0; d <= max && found < 0; d++)
		{
			trace.Add((int[])v.Clone());
			for (var k = -d; k <= d; k += 2)
			{
				var x = k == -d || (k != d && v[offset + k - 1] < v[offset + k + 1]) ? v[offset + k + 1] : v[offset + k - 1] + 1;
				var y = x - k;
				while (x < n && y < m && comparer.Equals(a[a0 + x], b[b0 + y]))
				{
					x++;
					y++;
				}

				v[offset + k] = x;
				if (x >= n && y >= m)
				{
					found = d;
					break;
				}
			}
		}

		if (found < 0)
		{
			// Too different: show the whole block as removed then added.
			Emit(a, a0, a1, b, b0, b1, output);
			return;
		}

		// Backtrack from (n, m).
		var steps = new List<DiffLine>();
		int cx = n, cy = m;
		for (var d = found; d > 0; d--)
		{
			var vPrev = trace[d];
			var k = cx - cy;
			var prevK = k == -d || (k != d && vPrev[offset + k - 1] < vPrev[offset + k + 1]) ? k + 1 : k - 1;
			var prevX = vPrev[offset + prevK];
			var prevY = prevX - prevK;
			while (cx > prevX && cy > prevY)
			{
				cx--;
				cy--;
				steps.Add(new(DiffKind.Equal, a0 + cx + 1, b0 + cy + 1, a[a0 + cx]));
			}

			if (cx == prevX)
			{
				cy--;
				steps.Add(new(DiffKind.Added, 0, b0 + cy + 1, b[b0 + cy]));
			}
			else
			{
				cx--;
				steps.Add(new(DiffKind.Removed, a0 + cx + 1, 0, a[a0 + cx]));
			}
		}

		while (cx > 0 && cy > 0)
		{
			cx--;
			cy--;
			steps.Add(new(DiffKind.Equal, a0 + cx + 1, b0 + cy + 1, a[a0 + cx]));
		}

		steps.Reverse();
		output.AddRange(steps);
	}

	private static void Emit(IReadOnlyList<string> a, int a0, int a1, IReadOnlyList<string> b, int b0, int b1, List<DiffLine> output)
	{
		for (var i = a0; i < a1; i++)
			output.Add(new(DiffKind.Removed, i + 1, 0, a[i]));
		for (var j = b0; j < b1; j++)
			output.Add(new(DiffKind.Added, 0, j + 1, b[j]));
	}

	private sealed class WhitespaceInsensitive : IEqualityComparer<string>
	{
		public static readonly WhitespaceInsensitive Instance = new();

		public bool Equals(string? x, string? y)
			=> string.Equals(Normalize(x), Normalize(y), StringComparison.Ordinal);

		public int GetHashCode(string obj)
			=> Normalize(obj).GetHashCode(StringComparison.Ordinal);

		private static string Normalize(string? s)
			=> string.Join(' ', (s ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
	}
}
