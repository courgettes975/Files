// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Services.Automation;
using Microsoft.Extensions.Logging;
using Nexus.Automation.Rules;
using System.Collections.ObjectModel;
using System.IO;

namespace Files.App.ViewModels.Automation
{
	/// <summary>A line of the activity log.</summary>
	public sealed class AutomationLogItem(AutomationEvent e)
	{
		public string TimeText
			=> e.TimeUtc.ToLocalTime().ToString("T");

		public string Text
			=> e.Failed
				? string.Format(Strings.AutomationLogFailed.GetLocalizedResource(), e.RuleName, Path.GetFileName(e.Source), e.Error)
				: e.Target is null
					? string.Format(Strings.AutomationLogRecycled.GetLocalizedResource(), e.RuleName, Path.GetFileName(e.Source))
					: string.Format(Strings.AutomationLogDone.GetLocalizedResource(), e.RuleName, Path.GetFileName(e.Source), e.Target);

		public double Opacity
			=> e.Failed ? 1 : 0.85;
	}

	/// <summary>A rule in the list.</summary>
	public sealed class AutomationRuleItem(AutomationRule rule)
	{
		public AutomationRule Rule { get; } = rule;

		public string Name
			=> string.IsNullOrWhiteSpace(Rule.Name) ? Path.GetFileName(Path.TrimEndingDirectorySeparator(Rule.Folder)) : Rule.Name;

		public string Description
			=> $"{Rule.Folder}  >  {AutomationViewModel.ActionName(Rule.Action)}{(string.IsNullOrEmpty(Rule.Patterns) ? string.Empty : $"  ({Rule.Patterns})")}";

		public bool Enabled
			=> Rule.Enabled;
	}

	/// <summary>
	/// View model of the automations window: list of rules, editor, activity log.
	/// </summary>
	public sealed partial class AutomationViewModel : ObservableObject, IDisposable
	{
		private readonly AutomationService _service;

		public AutomationViewModel(AutomationService service)
		{
			_service = service;
			_service.Rules.CollectionChanged += Rules_CollectionChanged;
			_service.Log.CollectionChanged += Log_CollectionChanged;
			RefreshRules();
			foreach (var e in _service.Log)
				Log.Add(new AutomationLogItem(e));
		}

		public ObservableCollection<AutomationRuleItem> Rules { get; } = [];

		public ObservableCollection<AutomationLogItem> Log { get; } = [];

		public IReadOnlyList<string> ActionNames { get; } = Enum.GetValues<RuleAction>().Select(ActionName).ToList();

		public static string ActionName(RuleAction action)
			=> action switch
			{
				RuleAction.Move => Strings.AutomationActionMove.GetLocalizedResource(),
				RuleAction.Copy => Strings.AutomationActionCopy.GetLocalizedResource(),
				RuleAction.Rename => Strings.AutomationActionRename.GetLocalizedResource(),
				RuleAction.SortByDate => Strings.AutomationActionSortByDate.GetLocalizedResource(),
				RuleAction.SortByType => Strings.AutomationActionSortByType.GetLocalizedResource(),
				_ => Strings.AutomationActionRecycle.GetLocalizedResource(),
			};

		private AutomationRuleItem? _SelectedRule;
		public AutomationRuleItem? SelectedRule
		{
			get => _SelectedRule;
			set
			{
				if (SetProperty(ref _SelectedRule, value) && value is not null)
					Edit(value.Rule);
			}
		}

		// Editor fields.
		private string _editingId = string.Empty;

		private string _Name = string.Empty;
		public string Name { get => _Name; set => SetProperty(ref _Name, value); }

		private bool _Enabled = true;
		public bool Enabled { get => _Enabled; set => SetProperty(ref _Enabled, value); }

		private string _Folder = string.Empty;
		public string Folder { get => _Folder; set => SetProperty(ref _Folder, value); }

		private bool _IncludeSubfolders;
		public bool IncludeSubfolders { get => _IncludeSubfolders; set => SetProperty(ref _IncludeSubfolders, value); }

		private string _Patterns = string.Empty;
		public string Patterns { get => _Patterns; set => SetProperty(ref _Patterns, value); }

		private double _MinSizeMb;
		public double MinSizeMb { get => _MinSizeMb; set => SetProperty(ref _MinSizeMb, double.IsNaN(value) ? 0 : Math.Max(0, value)); }

		private double _OlderThanDays;
		public double OlderThanDays { get => _OlderThanDays; set => SetProperty(ref _OlderThanDays, double.IsNaN(value) ? 0 : Math.Max(0, value)); }

		private int _ActionIndex;
		public int ActionIndex
		{
			get => _ActionIndex;
			set
			{
				if (SetProperty(ref _ActionIndex, value))
				{
					OnPropertyChanged(nameof(NeedsDestination));
					OnPropertyChanged(nameof(NeedsRenamePattern));
					OnPropertyChanged(nameof(NeedsDateFormat));
				}
			}
		}

		private string _Destination = string.Empty;
		public string Destination { get => _Destination; set => SetProperty(ref _Destination, value); }

		private string _RenamePattern = "{date:yyyy-MM-dd} {name}";
		public string RenamePattern { get => _RenamePattern; set => SetProperty(ref _RenamePattern, value); }

		private string _DateFolderFormat = "yyyy\\MM";
		public string DateFolderFormat { get => _DateFolderFormat; set => SetProperty(ref _DateFolderFormat, value); }

		public bool NeedsDestination
			=> (RuleAction)ActionIndex is RuleAction.Move or RuleAction.Copy or RuleAction.SortByDate or RuleAction.SortByType;

		public bool NeedsRenamePattern
			=> (RuleAction)ActionIndex == RuleAction.Rename;

		public bool NeedsDateFormat
			=> (RuleAction)ActionIndex == RuleAction.SortByDate;

		private string _StatusText = string.Empty;
		public string StatusText
		{
			get => _StatusText;
			private set => SetProperty(ref _StatusText, value);
		}

		public void New()
		{
			SelectedRule = null;
			Edit(new AutomationRule());
		}

		/// <summary>Saves the rule being edited.</summary>
		public AutomationRule? Save()
		{
			if (!Directory.Exists(Folder))
			{
				StatusText = Strings.AutomationFolderMissing.GetLocalizedResource();
				return null;
			}

			var action = (RuleAction)ActionIndex;
			if (action is RuleAction.Move or RuleAction.Copy && string.IsNullOrWhiteSpace(Destination))
			{
				StatusText = Strings.AutomationDestinationMissing.GetLocalizedResource();
				return null;
			}

			var rule = new AutomationRule
			{
				Id = string.IsNullOrEmpty(_editingId) ? Guid.NewGuid().ToString("N") : _editingId,
				Name = Name.Trim(),
				Enabled = Enabled,
				Folder = Folder.Trim(),
				IncludeSubfolders = IncludeSubfolders,
				Patterns = Patterns.Trim(),
				MinSize = (long)(MinSizeMb * 1024 * 1024),
				OlderThanDays = (int)OlderThanDays,
				Action = action,
				Destination = Destination.Trim(),
				RenamePattern = string.IsNullOrWhiteSpace(RenamePattern) ? "{date:yyyy-MM-dd} {name}" : RenamePattern.Trim(),
				DateFolderFormat = string.IsNullOrWhiteSpace(DateFolderFormat) ? "yyyy\\MM" : DateFolderFormat.Trim(),
			};

			_editingId = rule.Id;
			_service.Save(rule);
			SelectedRule = Rules.FirstOrDefault(item => item.Rule.Id == rule.Id);
			StatusText = Strings.AutomationSaved.GetLocalizedResource();
			return rule;
		}

		public void Delete()
		{
			if (Rules.FirstOrDefault(item => item.Rule.Id == _editingId) is { } item)
				_service.Delete(item.Rule);

			New();
			StatusText = string.Empty;
		}

		public async Task RunNowAsync()
		{
			if (Save() is not { } rule)
				return;

			StatusText = Strings.AutomationRunning.GetLocalizedResource();
			try
			{
				var count = await _service.RunNowAsync(rule);
				StatusText = string.Format(Strings.AutomationRunDone.GetLocalizedResource(), count);
			}
			catch (Exception ex)
			{
				App.Logger.LogInformation(ex, "Automation rule {Rule} could not run", rule.Name);
				StatusText = ex.Message;
			}
		}

		private void Edit(AutomationRule rule)
		{
			_editingId = rule.Id;
			Name = rule.Name;
			Enabled = rule.Enabled;
			Folder = rule.Folder;
			IncludeSubfolders = rule.IncludeSubfolders;
			Patterns = rule.Patterns;
			MinSizeMb = rule.MinSize / (1024.0 * 1024);
			OlderThanDays = rule.OlderThanDays;
			ActionIndex = (int)rule.Action;
			Destination = rule.Destination;
			RenamePattern = rule.RenamePattern;
			DateFolderFormat = rule.DateFolderFormat;
			StatusText = string.Empty;
		}

		private void RefreshRules()
		{
			var selected = _editingId;
			Rules.Clear();
			foreach (var rule in _service.Rules)
				Rules.Add(new AutomationRuleItem(rule));

			_SelectedRule = Rules.FirstOrDefault(item => item.Rule.Id == selected);
			OnPropertyChanged(nameof(SelectedRule));
		}

		private void Log_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
		{
			if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add && e.NewItems is not null)
			{
				foreach (AutomationEvent item in e.NewItems)
					Log.Insert(0, new AutomationLogItem(item));
			}

			while (Log.Count > _service.Log.Count && Log.Count > 0)
				Log.RemoveAt(Log.Count - 1);
		}

		private void Rules_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
			=> RefreshRules();

		public void Dispose()
		{
			_service.Rules.CollectionChanged -= Rules_CollectionChanged;
			_service.Log.CollectionChanged -= Log_CollectionChanged;
		}
	}
}
