// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Services.Sync;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Nexus.Sync.Versioning;
using Nexus.Sync.Sync;
using System.Collections.ObjectModel;
using System.IO;

namespace Files.App.ViewModels.Sync
{
	/// <summary>A saved backup, as shown in the list.</summary>
	public sealed class BackupJobItem(BackupJob job)
	{
		public BackupJob Job { get; } = job;

		public string Name
			=> Job.Name.Length > 0 ? Job.Name : System.IO.Path.GetFileName(Job.Source.TrimEnd('\\', '/'));

		public string DetailText
			=> FolderSyncViewModel.GetIntervalText(Job.IntervalMinutes);

		public string LastText
			=> Job.LastRunUtc is { } last ? $"{last.ToLocalTime():g} : {Job.LastResult}" : string.Empty;
	}

	/// <summary>One version of a backup.</summary>
	public sealed class BackupVersionItem(BackupVersion version)
	{
		public BackupVersion Version { get; } = version;

		public string DateText
			=> Version.CreatedUtc.ToLocalTime().ToString("g");

		public string DetailText
			=> Strings.BackupVersionDetail.GetLocalizedFormatResource(Version.FileCount, Version.TotalSize.ToSizeString(), Version.ChangedCount);
	}

	/// <summary>
	/// View model of the backup window: jobs, versions of the selected job, run and restore.
	/// </summary>
	public sealed partial class BackupViewModel : ObservableObject, IDisposable
	{
		private readonly FolderSyncService _service = Ioc.Default.GetRequiredService<FolderSyncService>();
		private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
		private CancellationTokenSource? _cancellation;
		private Guid? _editedId;

		public BackupViewModel()
		{
			_service.Backups.Changed += Store_Changed;
			ReloadJobs();
		}

		public ObservableCollection<BackupJobItem> Jobs { get; } = [];

		public ObservableCollection<BackupVersionItem> Versions { get; } = [];

		public IReadOnlyList<string> IntervalChoices { get; } = FolderSyncViewModel.Intervals.Select(FolderSyncViewModel.GetIntervalText).ToList();

		private BackupJobItem? _SelectedJob;
		public BackupJobItem? SelectedJob
		{
			get => _SelectedJob;
			set
			{
				if (SetProperty(ref _SelectedJob, value) && value is not null)
					Edit(value.Job);
			}
		}

		private BackupVersionItem? _SelectedVersion;
		public BackupVersionItem? SelectedVersion { get => _SelectedVersion; set => SetProperty(ref _SelectedVersion, value); }

		private string _Name = string.Empty;
		public string Name { get => _Name; set => SetProperty(ref _Name, value); }

		private string _Source = string.Empty;
		public string Source { get => _Source; set => SetProperty(ref _Source, value); }

		private string _Destination = string.Empty;
		public string Destination { get => _Destination; set => SetProperty(ref _Destination, value); }

		private double _KeepVersions = 30;
		public double KeepVersions { get => _KeepVersions; set => SetProperty(ref _KeepVersions, value); }

		private int _IntervalIndex;
		public int IntervalIndex { get => _IntervalIndex; set => SetProperty(ref _IntervalIndex, value); }

		private bool _IsBusy;
		public bool IsBusy
		{
			get => _IsBusy;
			private set
			{
				if (SetProperty(ref _IsBusy, value))
					OnPropertyChanged(nameof(IsIdle));
			}
		}

		public bool IsIdle
			=> !IsBusy;

		private double _ProgressValue;
		public double ProgressValue { get => _ProgressValue; private set => SetProperty(ref _ProgressValue, value); }

		private string _StatusText = string.Empty;
		public string StatusText { get => _StatusText; private set => SetProperty(ref _StatusText, value); }

		public void New(string? source = null)
		{
			_editedId = null;
			SelectedJob = null;
			Name = string.Empty;
			Source = source ?? string.Empty;
			Destination = string.Empty;
			KeepVersions = 30;
			IntervalIndex = Array.IndexOf(FolderSyncViewModel.Intervals, 1440);
			Versions.Clear();
			StatusText = string.Empty;
		}

		private void Edit(BackupJob job)
		{
			_editedId = job.Id;
			Name = job.Name;
			Source = job.Source;
			Destination = job.Destination;
			KeepVersions = job.KeepVersions;
			IntervalIndex = Math.Max(0, Array.IndexOf(FolderSyncViewModel.Intervals, job.IntervalMinutes));
			StatusText = string.Empty;
			LoadVersions();
		}

		public BackupJob? Save()
		{
			var source = Source.Trim().Trim('"');
			var destination = Destination.Trim().Trim('"');
			if (!Directory.Exists(source) || destination.Length == 0 || IsInside(destination, source))
			{
				StatusText = Strings.BackupInvalidFolders.GetLocalizedResource();
				return null;
			}

			var existing = _service.Backups.Jobs.FirstOrDefault(x => x.Id == _editedId);
			var job = (existing ?? new BackupJob()) with
			{
				Name = Name.Trim(),
				Source = source,
				Destination = destination,
				KeepVersions = (int)Math.Clamp(double.IsNaN(KeepVersions) ? 30 : KeepVersions, 1, 1000),
				IntervalMinutes = FolderSyncViewModel.Intervals[Math.Clamp(IntervalIndex, 0, FolderSyncViewModel.Intervals.Length - 1)],
			};
			_editedId = job.Id;
			_service.Backups.Save(job);
			StatusText = Strings.SyncSaved.GetLocalizedResource();
			return job;
		}

		public void Delete()
		{
			if (_editedId is { } id)
				_service.Backups.Remove(id);

			New();
		}

		public async Task RunAsync()
		{
			if (Save() is not { } job)
				return;

			await RunGuardedAsync(async token =>
			{
				var result = await _service.RunBackupAsync(job, Progress(), token);
				StatusText = FolderSyncService.Describe(result);
				LoadVersions();
			});
		}

		/// <summary>Copies the selected version into <paramref name="target"/>.</summary>
		public async Task RestoreAsync(string target)
		{
			if (SelectedVersion is not { } version || _service.Backups.Jobs.FirstOrDefault(x => x.Id == _editedId) is not { } job)
				return;

			await RunGuardedAsync(async token =>
			{
				var count = await VersionedBackup.RestoreAsync(job.Destination, version.Version.Id, target, null, Progress(), token);
				StatusText = Strings.BackupRestored.GetLocalizedFormatResource(count, target);
			});
		}

		public void Cancel()
			=> _cancellation?.Cancel();

		private Progress<SyncProgress> Progress()
			=> new(p =>
			{
				ProgressValue = p.Total == 0 ? 100 : 100.0 * p.Done / p.Total;
				StatusText = p.RelativePath;
			});

		private void LoadVersions()
		{
			Versions.Clear();
			var destination = _service.Backups.Jobs.FirstOrDefault(x => x.Id == _editedId)?.Destination;
			if (destination is null || !Directory.Exists(destination))
				return;

			try
			{
				foreach (var version in VersionedBackup.GetVersions(destination).Reverse())
					Versions.Add(new(version));
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				StatusText = ex.Message;
			}
		}

		private async Task RunGuardedAsync(Func<CancellationToken, Task> work)
		{
			_cancellation?.Dispose();
			_cancellation = new();
			IsBusy = true;
			ProgressValue = 0;
			try
			{
				await work(_cancellation.Token);
			}
			catch (OperationCanceledException)
			{
				StatusText = Strings.SyncCancelled.GetLocalizedResource();
			}
			catch (Exception ex)
			{
				App.Logger.LogInformation(ex, "Synchronisation failed");
				StatusText = ex.Message;
			}
			finally
			{
				IsBusy = false;
			}
		}

		private void Store_Changed(object? sender, EventArgs e)
			=> _dispatcher.TryEnqueue(ReloadJobs);

		private void ReloadJobs()
		{
			var selected = _editedId;
			Jobs.Clear();
			foreach (var job in _service.Backups.Jobs)
				Jobs.Add(new(job));

			_SelectedJob = Jobs.FirstOrDefault(item => item.Job.Id == selected);
			OnPropertyChanged(nameof(SelectedJob));
		}

		internal static bool IsInside(string path, string folder)
		{
			var p = System.IO.Path.GetFullPath(path).TrimEnd('\\', '/');
			var f = System.IO.Path.GetFullPath(folder).TrimEnd('\\', '/');
			return string.Equals(p, f, StringComparison.OrdinalIgnoreCase) || p.StartsWith(f + "\\", StringComparison.OrdinalIgnoreCase);
		}

		public void Dispose()
		{
			_service.Backups.Changed -= Store_Changed;
			_cancellation?.Cancel();
			_cancellation?.Dispose();
		}
	}
}
