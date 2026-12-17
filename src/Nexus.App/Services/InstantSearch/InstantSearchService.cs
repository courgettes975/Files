// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using Nexus.Search.Index;
using System.IO;
using Windows.Storage;

namespace Files.App.Services.InstantSearch
{
	/// <summary>
	/// Owns the instant search index: loads it at start, rebuilds it in the background, saves it from time to time.
	/// </summary>
	public sealed class InstantSearchService : IDisposable
	{
		private static readonly TimeSpan MaintenanceInterval = TimeSpan.FromMinutes(5);
		private static readonly TimeSpan RebuildInterval = TimeSpan.FromHours(6);

		private readonly SemaphoreSlim _rebuildLock = new(1, 1);
		private Timer? _timer;

		public InstantSearchService()
		{
			Index = new FileIndex(Path.Combine(ApplicationData.Current.LocalFolder.Path, "Search", "index.bin"));
		}

		public FileIndex Index { get; }

		/// <summary>The user's usual folders, used until they choose others.</summary>
		public static IReadOnlyList<string> DefaultRoots
		{
			get
			{
				var folders = new List<string>
				{
					Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
					Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
					Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
					Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
					Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
					Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
				};

				if (Environment.GetEnvironmentVariable("OneDrive") is { Length: > 0 } oneDrive)
					folders.Add(oneDrive);

				return folders
					.Where(folder => !string.IsNullOrEmpty(folder) && Directory.Exists(folder))
					.Distinct(StringComparer.OrdinalIgnoreCase)
					.ToList();
			}
		}

		/// <summary>Loads the saved index, then refreshes it in the background.</summary>
		public Task StartAsync()
			=> Task.Run(async () =>
			{
				var loaded = Index.Load();
				var roots = loaded && Index.Roots.Count > 0 ? Index.Roots : DefaultRoots;
				_timer = new Timer(_ => _ = MaintainAsync(), null, MaintenanceInterval, MaintenanceInterval);
				await RebuildAsync(roots);
			});

		/// <summary>Scans the folders again; with <paramref name="roots"/>, changes the indexed folders.</summary>
		public async Task RebuildAsync(IReadOnlyList<string>? roots = null)
		{
			await _rebuildLock.WaitAsync();
			try
			{
				await Index.RebuildAsync(roots ?? Index.Roots);
				Index.Save();
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "Instant search index rebuild failed");
			}
			finally
			{
				_rebuildLock.Release();
			}
		}

		public void Dispose()
		{
			_timer?.Dispose();
			SafetyExtensions.IgnoreExceptions(Index.Save, App.Logger);
			Index.Dispose();
		}

		private async Task MaintainAsync()
		{
			if (Index.IsBuilding)
				return;

			if (Index.IsStale || Index.LastBuiltUtc is not { } built || DateTime.UtcNow - built > RebuildInterval)
				await RebuildAsync();
			else
				SafetyExtensions.IgnoreExceptions(Index.Save, App.Logger);
		}
	}
}
