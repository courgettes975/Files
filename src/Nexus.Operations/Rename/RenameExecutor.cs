// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Operations.Rename;

/// <summary>
/// Renames files and folders in two steps (first to temporary names), so that names can be swapped or shifted
/// ("1, 2, 3" to "2, 3, 4"). If a rename fails, the ones already done are undone.
/// </summary>
public static class RenameExecutor
{
	/// <summary>Renames the items whose status is <see cref="RenameStatus.Ready"/>.</summary>
	/// <returns>The renames done, to pass to <see cref="Undo"/>.</returns>
	public static IReadOnlyList<RenameStep> Apply(IEnumerable<RenamePreview> plan)
		=> Run(plan.Where(item => item.IsChange).Select(item => new RenameStep(item.OldPath, item.NewPath)).ToList());

	/// <summary>Gives the items back their previous names.</summary>
	/// <returns>The renames done.</returns>
	public static IReadOnlyList<RenameStep> Undo(IReadOnlyList<RenameStep> steps)
		=> Run(steps.Select(step => new RenameStep(step.To, step.From)).ToList());

	private static List<RenameStep> Run(List<RenameStep> steps)
	{
		// Every item first gets a temporary name: this avoids clashes when names are swapped or only their case changes.
		var temporary = new List<RenameStep>();
		try
		{
			foreach (var step in steps)
			{
				var folder = Path.GetDirectoryName(step.From) ?? string.Empty;
				var temp = Path.Combine(folder, $"~nexus-{Guid.NewGuid():N}.tmp");
				Move(step.From, temp);
				temporary.Add(new RenameStep(step.From, temp));
			}
		}
		catch
		{
			foreach (var done in Enumerable.Reverse(temporary))
				TryMove(done.To, done.From);

			throw;
		}

		var finished = new List<RenameStep>();
		try
		{
			for (var i = 0; i < steps.Count; i++)
			{
				if (File.Exists(steps[i].To) || Directory.Exists(steps[i].To))
					throw new IOException($"Already exists: {steps[i].To}");

				Move(temporary[i].To, steps[i].To);
				finished.Add(steps[i]);
			}
		}
		catch
		{
			// Back to the original names: finished items from their new name, the others from their temporary name.
			foreach (var done in Enumerable.Reverse(finished))
				TryMove(done.To, done.From);

			for (var i = finished.Count; i < steps.Count; i++)
				TryMove(temporary[i].To, steps[i].From);

			throw;
		}

		return finished;
	}

	private static void Move(string from, string to)
	{
		if (Directory.Exists(from))
			Directory.Move(from, to);
		else
			File.Move(from, to);
	}

	private static void TryMove(string from, string to)
	{
		try
		{
			Move(from, to);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// Left with its temporary or new name; nothing more can be done here.
		}
	}
}
