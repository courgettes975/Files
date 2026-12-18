// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Services.InstantSearch;
using Microsoft.Extensions.Logging;
using Nexus.Search.Index;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.System;

namespace Files.App.ViewModels.InstantSearch
{
	/// <summary>
	/// View model of the instant search window: search by name as you type, or in file content.
	/// </summary>
	public sealed partial class InstantSearchViewModel : ObservableObject, IDisposable
	{
		private const int MaxResults = 300;

		private readonly Microsoft.UI.Dispatching.DispatcherQueue _dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
		private CancellationTokenSource? _search;

		public InstantSearchViewModel(InstantSearchService service)
		{
			Service = service;
			Service.Index.Changed += Index_Changed;
			Roots = new(Service.Index.Roots);

			OpenCommand = new AsyncRelayCommand(OpenSelectedAsync);
			OpenLocationCommand = new AsyncRelayCommand(OpenLocationAsync);
			CopyPathCommand = new RelayCommand(CopyPath);
			RemoveRootCommand = new RelayCommand<string>(RemoveRoot);
			RebuildCommand = new AsyncRelayCommand(() => RebuildAsync(null));
			RefreshStatus();
		}

		public InstantSearchService Service { get; }

		public ObservableCollection<InstantSearchResult> Results { get; } = [];

		public ObservableCollection<string> Roots { get; }

		private string _QueryText = string.Empty;
		public string QueryText
		{
			get => _QueryText;
			set
			{
				if (SetProperty(ref _QueryText, value))
					_ = SearchAsync(delay: true);
			}
		}

		private bool _SearchContent;
		/// <summary>False to search names, true to search inside files.</summary>
		public bool SearchContent
		{
			get => _SearchContent;
			set
			{
				if (SetProperty(ref _SearchContent, value))
					_ = SearchAsync(delay: false);
			}
		}

		private InstantSearchResult? _SelectedResult;
		public InstantSearchResult? SelectedResult
		{
			get => _SelectedResult;
			set
			{
				if (SetProperty(ref _SelectedResult, value))
					OnPropertyChanged(nameof(HasSelection));
			}
		}

		public bool HasSelection
			=> SelectedResult is not null;

		private bool _IsSearching;
		public bool IsSearching
		{
			get => _IsSearching;
			private set => SetProperty(ref _IsSearching, value);
		}

		private string _ResultText = string.Empty;
		public string ResultText
		{
			get => _ResultText;
			private set => SetProperty(ref _ResultText, value);
		}

		private string _IndexStatus = string.Empty;
		public string IndexStatus
		{
			get => _IndexStatus;
			private set => SetProperty(ref _IndexStatus, value);
		}

		private bool _IsBuilding;
		public bool IsBuilding
		{
			get => _IsBuilding;
			private set
			{
				if (SetProperty(ref _IsBuilding, value))
					OnPropertyChanged(nameof(CanRebuild));
			}
		}

		public bool CanRebuild
			=> !IsBuilding;

		public ICommand OpenCommand { get; }
		public ICommand OpenLocationCommand { get; }
		public ICommand CopyPathCommand { get; }
		public ICommand RemoveRootCommand { get; }
		public ICommand RebuildCommand { get; }

		/// <summary>Runs the search now, for example when Enter is pressed.</summary>
		public Task SearchNowAsync()
			=> SearchAsync(delay: false);

		public async Task OpenAsync(InstantSearchResult result)
		{
			try
			{
				if (result.Item.IsDirectory)
				{
					await NavigationHelpers.OpenPathInNewTab(result.Item.Path, true);
					return;
				}

				var file = await StorageFile.GetFileFromPathAsync(result.Item.Path);
				await Launcher.LaunchFileAsync(file);
			}
			catch (Exception ex)
			{
				App.Logger.LogInformation(ex, "Instant search could not open an item");
				ResultText = string.Format(Strings.InstantSearchCannotOpen.GetLocalizedResource(), result.Name);
			}
		}

		public Task AddRootAsync(string folder)
		{
			if (Roots.Contains(folder, StringComparer.OrdinalIgnoreCase))
				return Task.CompletedTask;

			Roots.Add(folder);
			return RebuildAsync(Roots.ToList());
		}

		public void Dispose()
		{
			Service.Index.Changed -= Index_Changed;
			_search?.Cancel();
		}

		private async Task SearchAsync(bool delay)
		{
			_search?.Cancel();
			var cancellation = _search = new CancellationTokenSource();
			var token = cancellation.Token;
			var query = SearchQuery.Parse(QueryText);
			var content = SearchContent;

			try
			{
				if (delay)
					await Task.Delay(content ? 400 : 120, token);

				Results.Clear();
				SelectedResult = null;
				if (query.IsEmpty || (content && query.Words.Count == 0))
				{
					ResultText = string.Empty;
					return;
				}

				IsSearching = true;
				if (!content)
				{
					var items = await Task.Run(() => Service.Index.Search(query, MaxResults), token);
					token.ThrowIfCancellationRequested();
					foreach (var item in items)
						Results.Add(new InstantSearchResult(item));
				}
				else
				{
					var files = await Task.Run(() => Service.Index.FilesMatchingFilters(query), token);
					await foreach (var match in ContentSearch.SearchAsync(files, query.Phrase, MaxResults, token))
						Results.Add(new InstantSearchResult(match.Item, match.Excerpt));
				}

				ResultText = Results.Count >= MaxResults
					? string.Format(Strings.InstantSearchTooManyResults.GetLocalizedResource(), MaxResults)
					: string.Format(Strings.InstantSearchResultCount.GetLocalizedResource(), Results.Count);
			}
			catch (OperationCanceledException)
			{
				// A newer search replaced this one.
			}
			catch (Exception ex)
			{
				App.Logger.LogInformation(ex, "Instant search failed");
				ResultText = ex.Message;
			}
			finally
			{
				if (_search == cancellation)
					IsSearching = false;
			}
		}

		private Task OpenSelectedAsync()
			=> SelectedResult is { } result ? OpenAsync(result) : Task.CompletedTask;

		private Task OpenLocationAsync()
			=> SelectedResult is { } result ? NavigationHelpers.OpenPathInNewTab(result.Folder, true) : Task.CompletedTask;

		private void CopyPath()
		{
			if (SelectedResult is not { } result)
				return;

			var package = new DataPackage();
			package.SetText(result.Item.Path);
			Clipboard.SetContent(package);
		}

		private void RemoveRoot(string? folder)
		{
			if (folder is null || !Roots.Remove(folder))
				return;

			_ = RebuildAsync(Roots.ToList());
		}

		private async Task RebuildAsync(IReadOnlyList<string>? roots)
		{
			IsBuilding = true;
			IndexStatus = Strings.InstantSearchIndexing.GetLocalizedResource();
			await Service.RebuildAsync(roots);
			RefreshStatus();
		}

		private void Index_Changed(object? sender, EventArgs e)
			=> _dispatcher.TryEnqueue(RefreshStatus);

		private void RefreshStatus()
		{
			IsBuilding = Service.Index.IsBuilding;
			IndexStatus = IsBuilding
				? Strings.InstantSearchIndexing.GetLocalizedResource()
				: Service.Index.LastBuiltUtc is { } built
					? string.Format(Strings.InstantSearchIndexStatus.GetLocalizedResource(), Service.Index.Count, built.ToLocalTime().ToString("g"))
					: Strings.InstantSearchIndexing.GetLocalizedResource();

			if (!IsBuilding && !Roots.SequenceEqual(Service.Index.Roots, StringComparer.OrdinalIgnoreCase) && Service.Index.Roots.Count > 0)
			{
				Roots.Clear();
				foreach (var root in Service.Index.Roots)
					Roots.Add(root);
			}
		}
	}
}
