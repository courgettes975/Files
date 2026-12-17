// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Operations.Space
{
	/// <summary>A rectangle of a treemap.</summary>
	public readonly record struct TreemapRect(int Index, double X, double Y, double Width, double Height);

	/// <summary>
	/// Squarified treemap: lays out sizes as rectangles whose areas are proportional to the sizes,
	/// keeping them as close to squares as possible.
	/// </summary>
	public static class Treemap
	{
		/// <param name="sizes">Sizes, largest first for the best result. Zero or negative sizes get no rectangle.</param>
		public static IReadOnlyList<TreemapRect> Layout(IReadOnlyList<double> sizes, double width, double height)
		{
			var result = new List<TreemapRect>(sizes.Count);
			var total = sizes.Where(size => size > 0).Sum();
			if (total <= 0 || width <= 0 || height <= 0)
				return result;

			// Areas in pixels, kept with their index.
			var scale = width * height / total;
			var items = sizes.Select((size, index) => (Index: index, Area: size * scale)).Where(item => item.Area > 0).ToList();

			double x = 0, y = 0, w = width, h = height;
			var row = new List<(int Index, double Area)>();
			var position = 0;
			while (position < items.Count)
			{
				var side = Math.Min(w, h);
				var item = items[position];
				if (row.Count == 0 || Worst(row, side) >= Worst([.. row, item], side))
				{
					row.Add(item);
					position++;
					continue;
				}

				LayoutRow(row, ref x, ref y, ref w, ref h, result);
				row.Clear();
			}

			if (row.Count > 0)
				LayoutRow(row, ref x, ref y, ref w, ref h, result);

			return result;
		}

		/// <summary>Largest ratio between the long and short side of the rectangles of a row.</summary>
		private static double Worst(List<(int Index, double Area)> row, double side)
		{
			var sum = row.Sum(item => item.Area);
			var max = row.Max(item => item.Area);
			var min = row.Min(item => item.Area);
			var side2 = side * side;
			var sum2 = sum * sum;
			return Math.Max(side2 * max / sum2, sum2 / (side2 * min));
		}

		private static void LayoutRow(List<(int Index, double Area)> row, ref double x, ref double y, ref double w, ref double h, List<TreemapRect> result)
		{
			var sum = row.Sum(item => item.Area);
			if (w >= h)
			{
				// Column on the left.
				var columnWidth = sum / h;
				var top = y;
				foreach (var item in row)
				{
					var itemHeight = item.Area / columnWidth;
					result.Add(new TreemapRect(item.Index, x, top, columnWidth, itemHeight));
					top += itemHeight;
				}

				x += columnWidth;
				w -= columnWidth;
			}
			else
			{
				// Row on the top.
				var rowHeight = sum / w;
				var left = x;
				foreach (var item in row)
				{
					var itemWidth = item.Area / rowHeight;
					result.Add(new TreemapRect(item.Index, left, y, itemWidth, rowHeight));
					left += itemWidth;
				}

				y += rowHeight;
				h -= rowHeight;
			}

			w = Math.Max(0, w);
			h = Math.Max(0, h);
		}
	}
}
