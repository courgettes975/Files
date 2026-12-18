// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Services.Sync;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Nexus.Sync.Sync;
using System.Collections.ObjectModel;
using System.IO;

namespace Files.App.ViewModels.Sync
{
	/// <summary>A saved job, as shown in the list.</summary>
	public sealed class SyncJobItem(SyncJob job)
	{
		public SyncJob Job { get; } = job;

		public string Name
			=> Job.Name.Length > 0 ? Job.Name : System.IO.Path.GetFileName(Job.Left.TrimEnd('\\', '/'));

		public string PathsText
			=> $"{Job.Left}  >  {Job.Right}";

		public string DetailText
			=> $"{FolderSyncViewModel.GetModeText(Job.Mode)}, {FolderSyncViewModel.GetIntervalText(Job.IntervalMinutes)}";

		public string LastText
			=> Job.LastRunUtc is { } last ? $"{last.ToLocalTime():g} : {Job.LastResult}" : string.Empty;
	}

	/// <summary>One planned action of the preview.</summary>
	public sealed class SyncActionItem(SyncAction action)
	{
		public string Path
			=> action.RelativePath;

		public string KindText
			=> (action.Kind switch
			{
				SyncActionKind.CopyToRight => Strings.SyncActionCopyToRight,
				SyncActionKind.CopyToLeft => Strings.SyncActionCopyToLeft,
				SyncActionKind.DeleteRight => Strings.SyncActionDeleteRight,
				_ => Strings.SyncActionConflict,
			}).GetLocalizedResource();

		public string Glyph
			=> action.Kind switch
			{
				SyncActionKind.CopyToRight => "\uE72A",
				SyncActionKind.CopyToLeft => "\uE72B",
				SyncActionKind.DeleteRight => "\uE74D",
				_ => "\uE7BA",
			};
	}

	/// <summary>
	/// View model of the folder synchronisation window: list of jobs, editor, preview and run.
	/// </summary>
	public sealed partial class FolderSyncViewModel : ObservableObject, IDisposable
	{
		/// <summary>Choices of the schedule box, in minutes; 0 is on demand.</summary>
		public static readonly int[] Intervals = [0, 15, 60, 360, 1440];

		private readonly FolderSyncService _service = Ioc.Default.GetRequiredService<FolderSyncService>();
		private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
		private CancellationTokenSource? _cancellation;
		private Guid? _editedId;

		public FolderSyncViewModel()
		{
			_service.Store.Changed += Store_Changed;
			ReloadJobs();
		}

		public ObservableCollection<SyncJobItem> Jobs { get; } = [];

		public ObservableCollection<SyncActionItem> Preview { get; } = [];

		public IReadOnlyList<string> ModeChoices { get; } =
		[
			GetModeText(SyncMode.Mirror),
			GetModeText(SyncMode.Update),
			GetModeText(SyncMode.TwoWay),
		];

		public IReadOnlyList<string> IntervalChoices { get; } = Intervals.Select(GetIntervalText).ToList();

		private SyncJobItem? _SelectedJob;
		public SyncJobItem? SelectedJob
		{
			get => _SelectedJob;
			set
			{
				if (SetProperty(ref _SelectedJob, value) && value is not null)
					Edit(value.Job);
			}
		}

		private string _Name = string.Empty;
		public string Name { get => _Name; set => SetProperty(ref _Name, value); }

		private string _Left = string.Empty;
		public string Left { get => _Left; set => SetProperty(ref _Left, value); }

		private string _Right = string.Empty;
		public string Right { get => _Right; set => SetProperty(ref _Right, value); }

		private int _ModeIndex = (int)SyncMode.Update;
		public int ModeIndex
		{
			get => _ModeIndex;
			set
			{
				if (SetProperty(ref _ModeIndex, value))
					OnPropertyChanged(nameof(ModeHint));
			}
		}

		public string ModeHint
			=> ((SyncMode)Math.Max(0, ModeIndex) switch
			{
				SyncMode.Mirror => Strings.SyncModeMirrorHint,
				SyncMode.TwoWay => Strings.SyncModeTwoWayHint,
				_ => Strings.SyncModeUpdateHint,
			}).GetLocalizedResource();

		private int _IntervalIndex;
		public int IntervalIndex { get => _IntervalIndex; set => SetProperty(ref _IntervalIndex, value); }

		private bool _CompareContent;
		public bool CompareContent { get => _CompareContent; set => SetProperty(ref _CompareContent, value); }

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

		/// <summary>Empty editor; the left folder is filled when the window is opened on a folder.</summary>
		public void New(string? left = null)
		{
			_editedId = null;
			SelectedJob = null;
			Name = string.Empty;
			Left = left ?? string.Empty;
			Right = string.Empty;
			ModeIndex = (int)SyncMode.Update;
			IntervalIndex = 0;
			CompareContent = false;
			Preview.Clear();
			StatusText = string.Empty;
		}

		private void Edit(SyncJob job)
		{
			_editedId = job.Id;
			Name = job.Name;
			Left = job.Left;
			Right = job.Right;
			ModeIndex = (int)job.Mode;
			IntervalIndex = Math.Max(0, Array.IndexOf(Intervals, job.IntervalMinutes));
			CompareContent = job.CompareContent;
			Preview.Clear();
			StatusText = string.Empty;
		}

		/// <summary>Saves the editor as a job; returns null when the folders are not valid.</summary>
		public SyncJob? Save()
		{
			var left = Left.Trim().Trim('"');
			var right = Right.Trim().Trim('"');
			if (!Directory.Exists(left) || right.Length == 0 || SamePath(left, right))
			{
				StatusText = Strings.SyncInvalidFolders.GetLocalizedResource();
				return null;
			}

			var existing = _service.Store.Jobs.FirstOrDefault(x => x.Id == _editedId);
			var job = (existing ?? new SyncJob()) with
			{
				Name = Name.Trim(),
				Left = left,
				Right = right,
				Mode = (SyncMode)Math.Max(0, ModeIndex),
				IntervalMinutes = Intervals[Math.Clamp(IntervalIndex, 0, Intervals.Length - 1)],
				CompareContent = CompareContent,
			};
			_editedId = job.Id;
			_service.Store.Save(job);
			StatusText = Strings.SyncSaved.GetLocalizedResource();
			return job;
		}

		public void Delete()
		{
			if (_editedId is { } id)
				_service.Store.Remove(id);

			New();
		}

		public async Task PreviewAsync()
		{
			if (Save() is not { } job)
				return;

			await RunGuardedAsync(async token =>
			{
				var actions = await FolderSync.PlanAsync(job.Left, job.Right, job.Mode, job.CompareContent, token);
				Preview.Clear();
				foreach (var action in actions)
					Preview.Add(new(action));

				StatusText = actions.Count == 0
					? Strings.SyncNothingToDo.GetLocalizedResource()
					: Strings.SyncPlanned.GetLocalizedFormatResource(actions.Count);
			});
		}

		public async Task RunAsync()
		{
			if (Save() is not { } job)
				return;

			await RunGuardedAsync(async token =>
			{
				var progress = new Progress<SyncProgress>(p =>
				{
					ProgressValue = p.Total == 0 ? 100 : 100.0 * p.Done / p.Total;
					StatusText = p.RelativePath;
				});
				var result = await _service.RunAsync(job, progress, token);
				Preview.Clear();
				StatusText = FolderSyncService.Describe(result);
				foreach (var failure in result.Failures)
					App.Logger.LogWarning("Folder sync could not process '{Path}': {Error}", LogPathHelper.RedactPath(failure.Path), failure.Error);
			});
		}

		public void Cancel()
			=> _cancellation?.Cancel();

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
			foreach (var job in _service.Store.Jobs)
				Jobs.Add(new(job));

			// Keeps the selection without reloading the editor.
			_SelectedJob = Jobs.FirstOrDefault(item => item.Job.Id == selected);
			OnPropertyChanged(nameof(SelectedJob));
		}

		private static bool SamePath(string a, string b)
			=> string.Equals(System.IO.Path.GetFullPath(a).TrimEnd('\\', '/'), System.IO.Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

		internal static string GetModeText(SyncMode mode)
			=> (mode switch
			{
				SyncMode.Mirror => Strings.SyncModeMirror,
				SyncMode.TwoWay => Strings.SyncModeTwoWay,
				_ => Strings.SyncModeUpdate,
			}).GetLocalizedResource();

		internal static string GetIntervalText(int minutes)
			=> minutes switch
			{
				0 => Strings.SyncOnDemand.GetLocalizedResource(),
				< 60 => Strings.SyncEveryMinutes.GetLocalizedFormatResource(minutes),
				_ => Strings.SyncEveryHours.GetLocalizedFormatResource(minutes / 60),
			};

		public void Dispose()
		{
			_service.Store.Changed -= Store_Changed;
			_cancellation?.Cancel();
			_cancellation?.Dispose();
		}
	}
}
