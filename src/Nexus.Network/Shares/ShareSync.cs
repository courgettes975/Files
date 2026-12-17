// Copyright (c) NEXUS
// Licensed under the MIT License.

using Nexus.Network.Protocol;
using Nexus.Network.Transfer;

namespace Nexus.Network.Shares;

/// <summary>
/// A local folder kept as a copy of a peer's shared folder.
/// </summary>
public sealed record ShareSubscription(Guid Id, Guid PeerId, string PeerName, Guid ShareId, string ShareName, string LocalFolder, DateTimeOffset? LastSync = null, bool AutoSync = true);

public enum SyncAction
{
	/// <summary>The file is missing locally.</summary>
	Download,

	/// <summary>The peer has a different version and the local file was not changed by the user.</summary>
	Update,

	/// <summary>Both sides changed the file: the local file is kept and the peer's version is saved next to it.</summary>
	Conflict,
}

public sealed record SyncItem(ShareEntry Remote, string LocalPath, SyncAction Action);

public sealed record SyncResult(int Downloaded, int Conflicts, int Failed, IReadOnlyList<string> Errors)
{
	public int Changed
		=> Downloaded + Conflicts;
}

/// <summary>
/// One-way synchronization from a peer's shared folder to a local folder. Nothing is ever deleted locally.
/// </summary>
public static class ShareSync
{
	/// <summary>Difference between write times still taken as equal (FAT and network file systems round them).</summary>
	public static readonly TimeSpan TimeTolerance = TimeSpan.FromSeconds(2);

	/// <summary>
	/// Compares the peer's files with the local folder.
	/// </summary>
	/// <param name="lastSync">End of the previous synchronization; a local file written after it was changed by the user.</param>
	public static List<SyncItem> Plan(IEnumerable<ShareEntry> remote, string localFolder, DateTimeOffset? lastSync)
	{
		var plan = new List<SyncItem>();
		foreach (var entry in remote)
		{
			if (entry.IsFolder || !TransferPaths.IsSafeRelativePath(entry.RelativePath))
				continue;

			var localPath = TransferPaths.Resolve(localFolder, entry.RelativePath);
			var local = new FileInfo(localPath);
			if (!local.Exists)
			{
				if (!Directory.Exists(localPath))
					plan.Add(new SyncItem(entry, localPath, SyncAction.Download));

				continue;
			}

			var remoteTime = ShareAccess.FromUnix(entry.Modified);
			if (local.Length == entry.Length && (local.LastWriteTimeUtc - remoteTime).Duration() <= TimeTolerance)
				continue;

			var changedLocally = lastSync is { } last && local.LastWriteTimeUtc > last.UtcDateTime + TimeTolerance;
			plan.Add(new SyncItem(entry, localPath, changedLocally ? SyncAction.Conflict : SyncAction.Update));
		}

		return plan;
	}

	/// <summary>Path where the peer's version of a conflicting file is saved: "name (peer).ext", numbered if needed.</summary>
	public static string ConflictPath(string localPath, string peerName)
	{
		var safePeer = new string(peerName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray()).Trim();
		if (safePeer.Length == 0)
			safePeer = "peer";

		var folder = Path.GetDirectoryName(localPath) ?? string.Empty;
		var candidate = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(localPath)} ({safePeer}){Path.GetExtension(localPath)}");
		return TransferPaths.GetAvailablePath(candidate);
	}

	/// <summary>
	/// Copies new and changed files of the peer's share into the subscription's folder.
	/// </summary>
	public static async Task<SyncResult> RunAsync(LanNode node, PeerInfo peer, ShareSubscription subscription, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
	{
		var remote = await node.BrowseShareAsync(peer, subscription.ShareId, string.Empty, true, cancellationToken).ConfigureAwait(false);
		Directory.CreateDirectory(subscription.LocalFolder);
		var plan = Plan(remote, subscription.LocalFolder, subscription.LastSync);

		int downloaded = 0, conflicts = 0, failed = 0;
		var errors = new List<string>();
		foreach (var item in plan)
		{
			cancellationToken.ThrowIfCancellationRequested();
			progress?.Report(item.Remote.RelativePath);

			var target = item.Action == SyncAction.Conflict ? ConflictPath(item.LocalPath, subscription.PeerName) : item.LocalPath;
			try
			{
				await node.DownloadShareFileAsync(peer, subscription.ShareId, item.Remote.RelativePath, target, null, cancellationToken).ConfigureAwait(false);
				if (item.Action == SyncAction.Conflict)
					conflicts++;
				else
					downloaded++;
			}
			catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
			{
				failed++;
				if (errors.Count < 20)
					errors.Add(item.Remote.RelativePath + ": " + ex.Message);
			}
		}

		return new SyncResult(downloaded, conflicts, failed, errors);
	}
}
