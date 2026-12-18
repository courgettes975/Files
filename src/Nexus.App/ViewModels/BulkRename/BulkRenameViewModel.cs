// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using Nexus.Operations.Rename;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Input;

namespace Files.App.ViewModels.BulkRename
{
	/// <summary>
	/// View model of the bulk rename window: options, live preview, rename and undo.
	/// </summary>
	public sealed partial class BulkRenameViewModel : ObservableObject
	{
		private readonly ConcurrentDictionary<string, DateTime?> _dateTaken = new(StringComparer.OrdinalIgnoreCase);
		private List<string> _paths = [];
		private IReadOnlyList<RenamePreview> _plan = [];
		private IReadOnlyList<RenameStep> _lastSteps = [];
		private CancellationTokenSource? _refresh;

		public BulkRenameViewModel()
		{
			ApplyCommand = new RelayCommand(Apply);
			UndoCommand = new RelayCommand(Undo);
			InsertTokenCommand = new RelayCommand<string>(token => Pattern += token);
		}

		public ObservableCollection<BulkRenameLine> Lines { get; } = [];

		public IReadOnlyList<string> CaseNames { get; } =
		[
			Strings.BulkRenameCaseKeep.GetLocalizedResource(),
			Strings.BulkRenameCaseLower.GetLocalizedResource(),
			Strings.BulkRenameCaseUpper.GetLocalizedResource(),
			Strings.BulkRenameCaseTitle.GetLocalizedResource(),
			Strings.BulkRenameCaseSentence.GetLocalizedResource(),
		];

		public IReadOnlyList<string> SortNames { get; } =
		[
			Strings.BulkRenameSortName.GetLocalizedResource(),
			Strings.BulkRenameSortDate.GetLocalizedResource(),
		];

		private string _Pattern = "{name}";
		public string Pattern { get => _Pattern; set => SetAndRefresh(ref _Pattern, value); }

		private string _Find = string.Empty;
		public string Find { get => _Find; set => SetAndRefresh(ref _Find, value); }

		private string _Replace = string.Empty;
		public string Replace { get => _Replace; set => SetAndRefresh(ref _Replace, value); }

		private bool _UseRegex;
		public bool UseRegex { get => _UseRegex; set => SetAndRefresh(ref _UseRegex, value); }

		private bool _MatchCase;
		public bool MatchCase { get => _MatchCase; set => SetAndRefresh(ref _MatchCase, value); }

		private int _CaseIndex;
		public int CaseIndex { get => _CaseIndex; set => SetAndRefresh(ref _CaseIndex, value); }

		private bool _LowerCaseExtension;
		public bool LowerCaseExtension { get => _LowerCaseExtension; set => SetAndRefresh(ref _LowerCaseExtension, value); }

		private double _CounterStart = 1;
		public double CounterStart { get => _CounterStart; set => SetAndRefresh(ref _CounterStart, double.IsNaN(value) ? 1 : value); }

		private double _CounterStep = 1;
		public double CounterStep { get => _CounterStep; set => SetAndRefresh(ref _CounterStep, double.IsNaN(value) ? 1 : value); }

		private int _SortIndex;
		public int SortIndex
		{
			get => _SortIndex;
			set
			{
				if (SetProperty(ref _SortIndex, value))
				{
					SortPaths();
					_ = RefreshAsync();
				}
			}
		}

		private string _SummaryText = string.Empty;
		public string SummaryText
		{
			get => _SummaryText;
			private set => SetProperty(ref _SummaryText, value);
		}

		private bool _CanApply;
		public bool CanApply
		{
			get => _CanApply;
			private set => SetProperty(ref _CanApply, value);
		}

		private bool _CanUndo;
		public bool CanUndo
		{
			get => _CanUndo;
			private set => SetProperty(ref _CanUndo, value);
		}

		public ICommand ApplyCommand { get; }
		public ICommand UndoCommand { get; }
		public ICommand InsertTokenCommand { get; }

		/// <summary>Sets the files and folders to rename.</summary>
		public void SetItems(IReadOnlyList<string> paths)
		{
			_paths = paths.Where(path => File.Exists(path) || Directory.Exists(path)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
			_lastSteps = [];
			CanUndo = false;
			SortPaths();
			_ = RefreshAsync();
		}

		private void SetAndRefresh<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
		{
			if (SetProperty(ref field, value, propertyName))
				_ = RefreshAsync();
		}

		private void SortPaths()
		{
			_paths = SortIndex == 1
				? _paths.OrderBy(path => File.GetLastWriteTimeUtc(path)).ThenBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase).ToList()
				: _paths.OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase).ToList();
		}

		private RenameOptions BuildOptions()
			=> new()
			{
				Pattern = Pattern,
				Find = Find,
				Replace = Replace,
				UseRegex = UseRegex,
				MatchCase = MatchCase,
				Case = (RenameCase)Math.Clamp(CaseIndex, 0, 4),
				LowerCaseExtension = LowerCaseExtension,
				CounterStart = (int)CounterStart,
				CounterStep = (int)CounterStep,
			};

		private async Task RefreshAsync()
		{
			_refresh?.Cancel();
			var cancellation = _refresh = new CancellationTokenSource();
			var paths = _paths;
			var options = BuildOptions();

			try
			{
				await Task.Delay(120, cancellation.Token);
				var plan = await Task.Run(() => RenamePlanner.Plan(paths, options, ReadDateTaken), cancellation.Token);
				if (cancellation.IsCancellationRequested)
					return;

				_plan = plan;
				Lines.Clear();
				foreach (var preview in plan)
					Lines.Add(new BulkRenameLine(preview));

				var ready = plan.Count(item => item.Status == RenameStatus.Ready);
				var problems = plan.Count(item => item.Status is RenameStatus.Invalid or RenameStatus.Duplicate or RenameStatus.Exists);
				SummaryText = string.Format(Strings.BulkRenameSummary.GetLocalizedResource(), ready, plan.Count, problems);
				CanApply = ready > 0 && problems == 0;
			}
			catch (OperationCanceledException)
			{
			}
			catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
			{
				// The regular expression being typed is not complete yet.
				_plan = [];
				SummaryText = Strings.BulkRenameInvalidRegex.GetLocalizedResource();
				CanApply = false;
			}
		}

		private DateTime? ReadDateTaken(string path)
			=> _dateTaken.GetOrAdd(path, ExifDate.Read);

		private void Apply()
		{
			if (!CanApply)
				return;

			try
			{
				var steps = RenameExecutor.Apply(_plan);
				_lastSteps = steps;
				CanUndo = steps.Count > 0;
				ReplacePaths(steps);
				SummaryText = string.Format(Strings.BulkRenameDone.GetLocalizedResource(), steps.Count);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				App.Logger.LogInformation(ex, "Bulk rename failed");
				SummaryText = string.Format(Strings.BulkRenameFailed.GetLocalizedResource(), ex.Message);
				CanApply = false;
			}

			_ = RefreshAsync();
		}

		private void Undo()
		{
			if (_lastSteps.Count == 0)
				return;

			try
			{
				var steps = RenameExecutor.Undo(_lastSteps);
				_lastSteps = [];
				CanUndo = false;
				ReplacePaths(steps);
				SummaryText = string.Format(Strings.BulkRenameUndone.GetLocalizedResource(), steps.Count);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				App.Logger.LogInformation(ex, "Bulk rename undo failed");
				SummaryText = string.Format(Strings.BulkRenameFailed.GetLocalizedResource(), ex.Message);
			}

			_ = RefreshAsync();
		}

		/// <summary>Follows the items under their new names.</summary>
		private void ReplacePaths(IReadOnlyList<RenameStep> steps)
		{
			var moved = steps.ToDictionary(step => step.From, step => step.To, StringComparer.OrdinalIgnoreCase);
			_paths = _paths.Select(path => moved.TryGetValue(Path.GetFullPath(path), out var to) ? to : path).ToList();
			_dateTaken.Clear();
		}
	}
}
