// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Nexus.Automation.Rules;
using System.Collections.ObjectModel;
using System.IO;
using Windows.Storage;

namespace Files.App.Services.Automation
{
	/// <summary>
	/// Keeps the automation rules, runs them on the watched folders, and keeps a log of what they did.
	/// </summary>
	public sealed class AutomationService : IDisposable
	{
		private const int MaxLog = 300;

		private readonly RuleStore _store;
		private readonly AutomationEngine _engine;

		public AutomationService()
		{
			_store = new RuleStore(Path.Combine(ApplicationData.Current.LocalFolder.Path, "Automation"));
			_engine = new AutomationEngine(Recycle);
			_engine.Applied += Engine_Applied;
		}

		/// <summary>Changed on the UI thread only.</summary>
		public ObservableCollection<AutomationRule> Rules { get; } = [];

		/// <summary>Newest first. Changed on the UI thread only.</summary>
		public ObservableCollection<AutomationEvent> Log { get; } = [];

		private static DispatcherQueue Dispatcher
			=> MainWindow.Instance.DispatcherQueue;

		/// <summary>Loads the rules and starts watching. Call on the UI thread.</summary>
		public void Start()
		{
			Rules.Clear();
			foreach (var rule in _store.Load())
				Rules.Add(rule);

			_engine.SetRules(Rules);
		}

		public void Save(AutomationRule rule)
		{
			var index = Rules.ToList().FindIndex(item => item.Id == rule.Id);
			if (index >= 0)
				Rules[index] = rule;
			else
				Rules.Add(rule);

			Persist();
		}

		public void Delete(AutomationRule rule)
		{
			var existing = Rules.FirstOrDefault(item => item.Id == rule.Id);
			if (existing is not null)
				Rules.Remove(existing);

			Persist();
		}

		public Task<int> RunNowAsync(AutomationRule rule)
			=> _engine.RunNowAsync(rule);

		private void Persist()
		{
			try
			{
				_store.Save(Rules);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				App.Logger.LogWarning(ex, "Could not save the automation rules");
			}

			_engine.SetRules(Rules.ToList());
		}

		private void Engine_Applied(object? sender, AutomationEvent e)
		{
			if (e.Failed)
				App.Logger.LogInformation("Automation {Rule} failed on {Path}: {Error}", e.RuleName, e.Source, e.Error);

			Dispatcher.TryEnqueue(() =>
			{
				Log.Insert(0, e);
				while (Log.Count > MaxLog)
					Log.RemoveAt(Log.Count - 1);
			});
		}

		private static bool Recycle(string path)
		{
			try
			{
				var (success, _) = FileOperationsHelpers.DeleteItemAsync([path], false, 0, false, null).GetAwaiter().GetResult();
				return success;
			}
			catch (Exception ex)
			{
				App.Logger.LogInformation(ex, "Could not recycle {Path}", path);
				return false;
			}
		}

		public void Dispose()
			=> _engine.Dispose();
	}
}
