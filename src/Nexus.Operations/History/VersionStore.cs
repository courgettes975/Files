// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nexus.Operations.History
{
	/// <summary>Why a version of a file was kept.</summary>
	[JsonConverter(typeof(JsonStringEnumConverter<VersionReason>))]
	public enum VersionReason
	{
		Manual,
		BeforeRestore,
		BeforeDelete,
	}

	/// <summary>A copy of a file kept by NEXUS.</summary>
	public sealed record FileVersion
	{
		public string OriginalPath { get; init; } = string.Empty;

		/// <summary>Name of the copy inside the folder of the file's versions.</summary>
		public string StoredName { get; init; } = string.Empty;

		public DateTime SavedUtc { get; init; }

		public DateTime LastWriteUtc { get; init; }

		public long Size { get; init; }

		public VersionReason Reason { get; init; }

		[JsonIgnore]
		public string StoredPath { get; internal set; } = string.Empty;
	}

	/// <summary>All the versions kept for one file, newest first.</summary>
	public sealed record VersionedFile(string OriginalPath, IReadOnlyList<FileVersion> Versions)
	{
		public DateTime LastSavedUtc
			=> Versions.Count > 0 ? Versions[0].SavedUtc : DateTime.MinValue;

		public long TotalSize
			=> Versions.Sum(version => version.Size);
	}

	[JsonSerializable(typeof(List<FileVersion>))]
	internal sealed partial class VersionJsonContext : JsonSerializerContext
	{
	}

	/// <summary>
	/// Keeps copies of files in a folder of its own: one sub-folder per original path, with a versions.json list.
	/// </summary>
	public sealed class VersionStore
	{
		private const string ListName = "versions.json";
		private readonly object _gate = new();

		public VersionStore(string root)
		{
			Root = root;
		}

		public string Root { get; }

		/// <summary>Largest file that is copied, in bytes.</summary>
		public long MaxFileSize { get; init; } = 200L * 1024 * 1024;

		/// <summary>Versions kept per file; the oldest go first.</summary>
		public int MaxVersionsPerFile { get; init; } = 20;

		/// <summary>Total size of the store, in bytes; the oldest versions go first.</summary>
		public long MaxTotalSize { get; init; } = 2L * 1024 * 1024 * 1024;

		/// <summary>Age after which a version is removed.</summary>
		public TimeSpan MaxAge { get; init; } = TimeSpan.FromDays(90);

		/// <summary>Copies a file into the store.</summary>
		/// <returns>The new version, or null when the file is missing or too large.</returns>
		public FileVersion? Save(string path, VersionReason reason = VersionReason.Manual)
		{
			var info = new FileInfo(path);
			if (!info.Exists || info.Length > MaxFileSize)
				return null;

			var fullPath = info.FullName;
			lock (_gate)
			{
				var folder = FolderOf(fullPath);
				Directory.CreateDirectory(folder);
				var saved = DateTime.UtcNow;
				var storedName = $"{saved:yyyyMMdd-HHmmss-fffffff}{info.Extension}";
				var storedPath = Path.Combine(folder, storedName);
				File.Copy(fullPath, storedPath, false);

				var version = new FileVersion
				{
					OriginalPath = fullPath,
					StoredName = storedName,
					SavedUtc = saved,
					LastWriteUtc = info.LastWriteTimeUtc,
					Size = info.Length,
					Reason = reason,
					StoredPath = storedPath,
				};

				var list = ReadList(folder);
				list.Add(version);
				var keep = list.OrderByDescending(item => item.SavedUtc).Take(MaxVersionsPerFile).ToList();
				foreach (var removed in list.Except(keep))
					TryDelete(Path.Combine(folder, removed.StoredName));

				WriteList(folder, keep);
				return version;
			}
		}

		/// <summary>Versions of one file, newest first.</summary>
		public IReadOnlyList<FileVersion> GetVersions(string path)
		{
			lock (_gate)
			{
				var folder = FolderOf(Path.GetFullPath(path));
				return ReadList(folder).OrderByDescending(item => item.SavedUtc).ToList();
			}
		}

		/// <summary>Every file that has versions, most recently saved first.</summary>
		public IReadOnlyList<VersionedFile> GetAll()
		{
			lock (_gate)
			{
				if (!Directory.Exists(Root))
					return [];

				return Directory.EnumerateDirectories(Root)
					.Select(ReadList)
					.Where(list => list.Count > 0)
					.Select(list => new VersionedFile(list[0].OriginalPath, list.OrderByDescending(item => item.SavedUtc).ToList()))
					.OrderByDescending(file => file.LastSavedUtc)
					.ToList();
			}
		}

		/// <summary>
		/// Puts a version back at its original path, or at another path.
		/// The file that is there now is kept as a version first.
		/// </summary>
		public void Restore(FileVersion version, string? targetPath = null)
		{
			var target = Path.GetFullPath(targetPath ?? version.OriginalPath);
			if (!File.Exists(version.StoredPath))
				throw new FileNotFoundException(null, version.StoredPath);

			if (File.Exists(target))
				Save(target, VersionReason.BeforeRestore);

			if (Path.GetDirectoryName(target) is { Length: > 0 } folder)
				Directory.CreateDirectory(folder);

			// Copy next to the target, then swap, so a failure never leaves half a file.
			var temp = target + ".nexusrestore";
			File.Copy(version.StoredPath, temp, true);
			File.Move(temp, target, true);
		}

		public void Delete(FileVersion version)
		{
			lock (_gate)
			{
				var folder = Path.GetDirectoryName(version.StoredPath)!;
				var list = ReadList(folder);
				list.RemoveAll(item => item.StoredName == version.StoredName);
				TryDelete(version.StoredPath);
				if (list.Count == 0)
					TryDeleteFolder(folder);
				else
					WriteList(folder, list);
			}
		}

		/// <summary>Removes versions that are too old, then the oldest ones while the store is too large.</summary>
		public void Prune()
		{
			lock (_gate)
			{
				if (!Directory.Exists(Root))
					return;

				var limit = DateTime.UtcNow - MaxAge;
				var all = new List<FileVersion>();
				foreach (var folder in Directory.EnumerateDirectories(Root))
				{
					var list = ReadList(folder);
					var expired = list.Where(item => item.SavedUtc < limit || !File.Exists(item.StoredPath)).ToList();
					foreach (var item in expired)
						TryDelete(item.StoredPath);

					list = list.Except(expired).ToList();
					if (list.Count == 0)
						TryDeleteFolder(folder);
					else if (expired.Count > 0)
						WriteList(folder, list);

					all.AddRange(list);
				}

				var total = all.Sum(item => item.Size);
				foreach (var item in all.OrderBy(item => item.SavedUtc))
				{
					if (total <= MaxTotalSize)
						break;

					total -= item.Size;
					var folder = Path.GetDirectoryName(item.StoredPath)!;
					var list = ReadList(folder);
					list.RemoveAll(other => other.StoredName == item.StoredName);
					TryDelete(item.StoredPath);
					if (list.Count == 0)
						TryDeleteFolder(folder);
					else
						WriteList(folder, list);
				}
			}
		}

		private string FolderOf(string fullPath)
		{
			var hash = SHA256.HashData(Encoding.UTF8.GetBytes(fullPath.ToUpperInvariant()));
			return Path.Combine(Root, Convert.ToHexString(hash, 0, 12));
		}

		private static List<FileVersion> ReadList(string folder)
		{
			var listPath = Path.Combine(folder, ListName);
			if (!File.Exists(listPath))
				return [];

			try
			{
				using var stream = File.OpenRead(listPath);
				var list = JsonSerializer.Deserialize(stream, VersionJsonContext.Default.ListFileVersion) ?? [];
				foreach (var item in list)
					item.StoredPath = Path.Combine(folder, item.StoredName);

				return list;
			}
			catch (Exception ex) when (ex is JsonException or IOException)
			{
				return [];
			}
		}

		private static void WriteList(string folder, List<FileVersion> list)
		{
			var listPath = Path.Combine(folder, ListName);
			var temp = listPath + ".tmp";
			using (var stream = File.Create(temp))
				JsonSerializer.Serialize(stream, list, VersionJsonContext.Default.ListFileVersion);

			File.Move(temp, listPath, true);
		}

		private static void TryDelete(string path)
		{
			try
			{
				File.Delete(path);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
			}
		}

		private static void TryDeleteFolder(string folder)
		{
			try
			{
				Directory.Delete(folder, true);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
			}
		}
	}
}
