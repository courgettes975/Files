// Copyright (c) Files Community
// Licensed under the MIT License.

using LibGit2Sharp;

namespace Nexus.Git
{
	/// <summary>
	/// Read-only repository queries that do not depend on the app.
	/// </summary>
	public static class GitRepositoryQueries
	{
		public static bool IsRepoValid(string path)
		{
			try
			{
				return Repository.IsValid(path);
			}
			catch
			{
				return false;
			}
		}

		public static IEnumerable<Branch> GetValidBranches(BranchCollection branches)
		{
			foreach (var branch in branches)
			{
				try
				{
					_ = branch.IsCurrentRepositoryHead;
				}
				catch (LibGit2SharpException)
				{
					continue;
				}

				yield return branch;
			}
		}

		public static BranchTrackingDetails? TryGetTrackingDetails(Branch branch)
		{
			try
			{
				return branch.TrackingDetails;
			}
			catch (LibGit2SharpException)
			{
				return null;
			}
		}

		public static string GetOriginRepositoryName(string? path)
		{
			if (string.IsNullOrWhiteSpace(path) || !IsRepoValid(path))
				return string.Empty;

			using var repository = new Repository(path);
			var repositoryUrl = repository.Network.Remotes.FirstOrDefault()?.Url;

			if (string.IsNullOrEmpty(repositoryUrl))
				return string.Empty;

			var repositoryName = repositoryUrl.Split('/').Last();
			return repositoryName[..repositoryName.LastIndexOf(".git")];
		}

		/// <summary>
		/// Lists the most recent local and remote branches, current head first.
		/// </summary>
		public static BranchItem[] ReadBranches(string path, int maxPerKind)
		{
			using var repository = new Repository(path);

			return GetValidBranches(repository.Branches)
				.OrderByDescending(b => b.Tip?.Committer.When)
				.GroupBy(b => b.IsRemote)
				.SelectMany(g => g.Take(maxPerKind))
				.OrderByDescending(b => b.IsCurrentRepositoryHead)
				.Select(b => new BranchItem(b.FriendlyName, b.IsCurrentRepositoryHead, b.IsRemote, TryGetTrackingDetails(b)?.AheadBy ?? 0, TryGetTrackingDetails(b)?.BehindBy ?? 0))
				.ToArray();
		}

		public static BranchItem? ReadHead(string path)
		{
			using var repository = new Repository(path);
			var branch = repository.Head;
			if (branch?.Tip is null)
				return null;

			var trackingDetails = TryGetTrackingDetails(branch);
			return new BranchItem(
				branch.FriendlyName,
				true,
				branch.IsRemote,
				trackingDetails?.AheadBy ?? 0,
				trackingDetails?.BehindBy ?? 0
			);
		}

		/// <summary>
		/// Returns the head branch name, or null if the repository was removed or corrupted.
		/// </summary>
		public static string? ReadHeadName(string path)
		{
			try
			{
				using var repository = new Repository(path);
				var branch = repository.Head;
				return branch?.Tip is null ? null : branch.FriendlyName;
			}
			catch (LibGit2SharpException)
			{
				return null;
			}
		}

		public static bool BranchExists(string repositoryPath, string branchName)
		{
			using var repository = new Repository(repositoryPath);
			return repository.Branches.Any(branch =>
				branch.FriendlyName.Equals(branchName, StringComparison.OrdinalIgnoreCase));
		}
	}
}
