// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using Nexus.Sync.Versioning;
using Nexus.Sync.Sync;
using System.IO;

namespace Files.App.Services.Sync
{
	/// <summary>
	/// Keeps the folder synchronisation and backup jobs and runs the scheduled ones while NEXUS is open.
	/// </summary>
	public sealed class FolderSyncService : IDisposable
	{
		private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(1);

		private readonly SemaphoreSlim _running = new(1, 1);
		private readonly CancellationTokenSource _stop = new();
		private bool _started;

		public FolderSyncService()
		{
			Store = new SyncJobStore(Path.Combine(AppStorage.LocalFolderPath, "Sync", "jobs.json"));
			Backups = new BackupJobStore(Path.Combine(AppStorage.LocalFolderPath, "Sync", "backups.json"));
		}

		public SyncJobStore Store { get; }

		public BackupJobStore Backups { get; }

		/// <summary>Starts the scheduler once.</summary>
		public void Start()
		{
			if (_started)
				return;

			_started = true;
			_ = ScheduleLoopAsync(_stop.Token);
		}

		/// <summary>Plans then runs one job (one at a time) and saves its result.</summary>
		public async Task<SyncResult> RunAsync(SyncJob job, IProgress<SyncProgress>? progress = null, CancellationToken cancellationToken = default)
		{
			await _running.WaitAsync(cancellationToken);
			try
			{
				var result = await FolderSync.SyncAsync(job.Left, job.Right, job.Mode, job.CompareContent, progress, cancellationToken);
				Save(job, Describe(result));
				return result;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				Save(job, ex.Message);
				throw;
			}
			finally
			{
				_running.Release();
			}
		}

		/// <summary>Runs one backup (one job at a time, syncs included) and saves its result.</summary>
		public async Task<BackupResult> RunBackupAsync(BackupJob job, IProgress<SyncProgress>? progress = null, CancellationToken cancellationToken = default)
		{
			await _running.WaitAsync(cancellationToken);
			try
			{
				var result = await VersionedBackup.RunAsync(job.Source, job.Destination, job.KeepVersions, progress, cancellationToken);
				SaveBackup(job, Describe(result));
				return result;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				SaveBackup(job, ex.Message);
				throw;
			}
			finally
			{
				_running.Release();
			}
		}

		public static string Describe(BackupResult result)
			=> result.VersionId is null
				? Strings.BackupNoChange.GetLocalizedResource()
				: Strings.BackupResultSummary.GetLocalizedFormatResource(result.Changed, result.Unchanged, result.Failures.Count);

		private void SaveBackup(BackupJob job, string text)
		{
			var current = Backups.Jobs.FirstOrDefault(x => x.Id == job.Id);
			if (current is not null)
				Backups.Save(current with { LastRunUtc = DateTime.UtcNow, LastResult = text });
		}

		public static string Describe(SyncResult result)
			=> Strings.SyncResultSummary.GetLocalizedFormatResource(result.Copied, result.Deleted, result.Conflicts.Count, result.Failures.Count);

		private void Save(SyncJob job, string text)
		{
			// The job may have been edited during the run: keep the edit, update only the result.
			var current = Store.Jobs.FirstOrDefault(x => x.Id == job.Id);
			if (current is not null)
				Store.Save(current with { LastRunUtc = DateTime.UtcNow, LastResult = text });
		}

		private async Task ScheduleLoopAsync(CancellationToken cancellationToken)
		{
			try
			{
				using var timer = new PeriodicTimer(CheckInterval);
				while (await timer.WaitForNextTickAsync(cancellationToken))
				{
					foreach (var job in Store.Jobs.Where(j => j.IsDue(DateTime.UtcNow)))
					{
						try
						{
							await RunAsync(job, null, cancellationToken);
						}
						catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
						{
							App.Logger.LogInformation(ex, "Scheduled folder synchronisation {Name} failed", job.Name);
						}
					}

					foreach (var job in Backups.Jobs.Where(j => j.IsDue(DateTime.UtcNow)))
					{
						try
						{
							await RunBackupAsync(job, null, cancellationToken);
						}
						catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
						{
							App.Logger.LogInformation(ex, "Scheduled backup {Name} failed", job.Name);
						}
					}
				}
			}
			catch (OperationCanceledException)
			{
			}
		}

		public void Dispose()
		{
			_stop.Cancel();
			_stop.Dispose();
			_running.Dispose();
		}
	}
}
