// Copyright (c) NEXUS
// Licensed under the MIT License.

using Nexus.Operations.Space;
using System.Collections.ObjectModel;
using System.IO;

namespace Files.App.ViewModels.DiskSpace
{
	/// <summary>
	/// View model of the disk space window: space analysis of a folder and duplicate files.
	/// </summary>
	public sealed partial class DiskSpaceViewModel : ObservableObject, IDisposable
	{
		private CancellationTokenSource? _work;

		public ObservableCollection<SpaceItem> Items { get; } = [];

		public ObservableCollection<SpaceItem> LargestFiles { get; } = [];

		public ObservableCollection<SpaceNode> Breadcrumb { get; } = [];

		public ObservableCollection<DuplicateGroupItem> Groups { get; } = [];

		// Concrete List: a collection expression typed IReadOnlyList<T> builds a compiler type
		// that WinRT cannot pass to ItemsSource, and the page crashed on load (E_INVALIDARG).
		public List<string> MinSizeNames { get; } =
		[
			Strings.DiskSpaceMinSizeAll.GetLocalizedResource(),
			(100L * 1024).ToSizeString(),
			(1024L * 1024).ToSizeString(),
			(10L * 1024 * 1024).ToSizeString(),
			(100L * 1024 * 1024).ToSizeString(),
		];

		private static readonly long[] MinSizes = [1, 100L * 1024, 1024L * 1024, 10L * 1024 * 1024, 100L * 1024 * 1024];

		/// <summary>Raised when the treemap has to be drawn again.</summary>
		public event EventHandler? ItemsChanged;

		private string _RootPath = string.Empty;
		public string RootPath
		{
			get => _RootPath;
			set => SetProperty(ref _RootPath, value);
		}

		private SpaceNode? _Current;
		public SpaceNode? Current
		{
			get => _Current;
			private set
			{
				if (SetProperty(ref _Current, value))
					ShowCurrent();
			}
		}

		private int _MinSizeIndex = 2;
		public int MinSizeIndex
		{
			get => _MinSizeIndex;
			set => SetProperty(ref _MinSizeIndex, value);
		}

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

		private string _StatusText = string.Empty;
		public string StatusText
		{
			get => _StatusText;
			private set => SetProperty(ref _StatusText, value);
		}

		private string _SummaryText = string.Empty;
		public string SummaryText
		{
			get => _SummaryText;
			private set => SetProperty(ref _SummaryText, value);
		}

		private string _DuplicateSummary = string.Empty;
		public string DuplicateSummary
		{
			get => _DuplicateSummary;
			private set => SetProperty(ref _DuplicateSummary, value);
		}

		public async Task ScanAsync()
		{
			if (!Directory.Exists(RootPath))
			{
				StatusText = Strings.DiskSpaceFolderMissing.GetLocalizedResource();
				return;
			}

			var cancellation = Begin();
			var progress = new Progress<ScanProgress>(p => StatusText = string.Format(Strings.DiskSpaceScanning.GetLocalizedResource(), p.Files, p.Bytes.ToSizeString(), p.CurrentFolder));
			try
			{
				var root = await SpaceScanner.ScanAsync(RootPath, progress, true, cancellation.Token);
				Breadcrumb.Clear();
				Current = root;
				LargestFiles.Clear();
				foreach (var file in SpaceScanner.LargestFiles(root, 50))
					LargestFiles.Add(new SpaceItem(file, root.Size));

				StatusText = root.Errors > 0 ? string.Format(Strings.DiskSpaceErrors.GetLocalizedResource(), root.Errors) : string.Empty;
			}
			catch (OperationCanceledException)
			{
				StatusText = Strings.DiskSpaceCancelled.GetLocalizedResource();
			}
			finally
			{
				End(cancellation);
			}
		}

		public async Task FindDuplicatesAsync()
		{
			if (!Directory.Exists(RootPath))
			{
				StatusText = Strings.DiskSpaceFolderMissing.GetLocalizedResource();
				return;
			}

			var cancellation = Begin();
			var progress = new Progress<DuplicateProgress>(p => StatusText = p.Total > 0
				? string.Format(Strings.DiskSpaceComparing.GetLocalizedResource(), p.Done, p.Total)
				: string.Format(Strings.DiskSpaceListing.GetLocalizedResource(), p.Done));
			try
			{
				var groups = await DuplicateFinder.FindAsync([RootPath], MinSizes[Math.Clamp(MinSizeIndex, 0, MinSizes.Length - 1)], progress, cancellation.Token);
				Groups.Clear();
				foreach (var group in groups.Take(2000))
					Groups.Add(new DuplicateGroupItem(group));

				DuplicateSummary = string.Format(Strings.DiskSpaceDuplicateSummary.GetLocalizedResource(), groups.Count, groups.Sum(group => group.Wasted).ToSizeString());
				StatusText = string.Empty;
			}
			catch (OperationCanceledException)
			{
				StatusText = Strings.DiskSpaceCancelled.GetLocalizedResource();
			}
			finally
			{
				End(cancellation);
			}
		}

		public void Cancel()
			=> _work?.Cancel();

		public void Open(SpaceItem item)
		{
			if (item.Node.IsFolder)
				Current = item.Node;
		}

		public void GoTo(SpaceNode node)
			=> Current = node;

		public Task OpenInExplorerAsync(SpaceNode node)
		{
			var folder = node.IsFolder ? node.Path : Path.GetDirectoryName(node.Path);
			return Directory.Exists(folder) ? NavigationHelpers.OpenPathInNewTab(folder, true) : Task.CompletedTask;
		}

		/// <summary>Ticks every copy but one in each group.</summary>
		public void SelectExtraCopies(bool keepNewest)
		{
			var remove = DuplicateFinder.SelectExtraCopies(Groups.Select(group => group.Group), keepNewest).ToHashSet(StringComparer.OrdinalIgnoreCase);
			foreach (var file in Groups.SelectMany(group => group.Files))
				file.IsSelected = remove.Contains(file.File.Path);
		}

		/// <summary>Sends the ticked copies to the recycle bin, through the active tab so the operation can be undone.</summary>
		public async Task RecycleSelectedAsync()
		{
			// Never remove every copy of a group.
			var selected = Groups
				.SelectMany(group => group.Files.All(file => file.IsSelected) ? group.Files.Skip(1) : group.Files)
				.Where(file => file.IsSelected)
				.ToList();

			if (selected.Count == 0)
				return;

			var shellPage = Ioc.Default.GetRequiredService<IContentPageContext>().ShellPage;
			if (shellPage is null)
			{
				StatusText = Strings.DiskSpaceNoTab.GetLocalizedResource();
				return;
			}

			var items = selected.Select(file => StorageHelpers.FromPathAndType(file.File.Path, FilesystemItemType.File)).ToList();
			var result = await shellPage.FilesystemHelpers.DeleteItemsAsync(items, DeleteConfirmationPolicies.Always, false, true);
			if (result is not (ReturnResult.Success or ReturnResult.InProgress))
				return;

			// Keep only the groups that still have duplicates.
			foreach (var group in Groups.ToList())
			{
				var left = group.Group.Files.Where(file => System.IO.File.Exists(file.Path)).ToList();
				Groups.Remove(group);
				if (left.Count > 1)
					Groups.Add(new DuplicateGroupItem(group.Group with { Files = left }));
			}

			DuplicateSummary = string.Format(Strings.DiskSpaceDuplicateSummary.GetLocalizedResource(), Groups.Count, Groups.Sum(group => group.Group.Wasted).ToSizeString());
		}

		private void ShowCurrent()
		{
			Items.Clear();
			if (Current is null)
				return;

			Breadcrumb.Clear();
			for (var node = Current; node is not null; node = node.Parent)
				Breadcrumb.Insert(0, node);

			foreach (var child in Current.Children.Take(300))
				Items.Add(new SpaceItem(child, Current.Size));

			SummaryText = string.Format(Strings.DiskSpaceSummary.GetLocalizedResource(), Current.Path, Current.Size.ToSizeString(), Current.FileCount);
			ItemsChanged?.Invoke(this, EventArgs.Empty);
		}

		private CancellationTokenSource Begin()
		{
			_work?.Cancel();
			var cancellation = _work = new CancellationTokenSource();
			IsBusy = true;
			return cancellation;
		}

		private void End(CancellationTokenSource cancellation)
		{
			if (_work == cancellation)
			{
				_work = null;
				IsBusy = false;
			}

			cancellation.Dispose();
		}

		public void Dispose()
			=> _work?.Cancel();
	}
}
