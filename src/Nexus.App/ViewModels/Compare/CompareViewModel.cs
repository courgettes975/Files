// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Nexus.Sync.Compare;
using System.Collections.ObjectModel;
using System.IO;

namespace Files.App.ViewModels.Compare
{
	/// <summary>One path of a folder comparison.</summary>
	public sealed class CompareEntryItem(CompareEntry entry)
	{
		public CompareEntry Entry { get; } = entry;

		public string Path
			=> Entry.RelativePath;

		public string Glyph
			=> Entry.IsFolder ? "\uE8B7" : "\uE8A5";

		public string StatusText
			=> CompareViewModel.GetStatusText(Entry.Status);

		public Brush? StatusBrush
			=> CompareViewModel.GetStatusBrush(Entry.Status);

		public string LeftText
			=> Describe(Entry.Left);

		public string RightText
			=> Describe(Entry.Right);

		/// <summary>Both sides are files that can be compared one against the other.</summary>
		public bool CanOpen
			=> Entry.Left is { IsFolder: false } && Entry.Right is { IsFolder: false };

		private static string Describe(CompareSide? side)
			=> side is null ? string.Empty
			: side.IsFolder ? side.LastWriteUtc.ToLocalTime().ToString("g")
			: $"{side.Size.ToSizeString()}  {side.LastWriteUtc.ToLocalTime():g}";
	}

	/// <summary>One row of a side by side text comparison.</summary>
	public sealed class DiffRowItem(SideBySideRow row)
	{
		public string LeftNumber
			=> row.LeftNumber > 0 ? row.LeftNumber.ToString() : string.Empty;

		public string RightNumber
			=> row.RightNumber > 0 ? row.RightNumber.ToString() : string.Empty;

		public string LeftText
			=> row.LeftText ?? string.Empty;

		public string RightText
			=> row.RightText ?? string.Empty;

		public Brush? LeftBrush
			=> CompareViewModel.GetDiffBrush(row.LeftText is null ? null : row.LeftKind);

		public Brush? RightBrush
			=> CompareViewModel.GetDiffBrush(row.RightText is null ? null : row.RightKind);
	}

	/// <summary>
	/// View model of the compare window: two folders (list of differences) or two files (text, image or binary).
	/// </summary>
	public sealed partial class CompareViewModel : ObservableObject, IDisposable
	{
		private const long MaxTextSize = 10 * 1024 * 1024;
		private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
		{
			".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".ico", ".heic",
		};

		private CancellationTokenSource? _cancellation;
		private IReadOnlyList<CompareEntry> _folderResult = [];
		private (string Left, string Right)? _parentFolders;

		public ObservableCollection<CompareEntryItem> Entries { get; } = [];

		public ObservableCollection<DiffRowItem> Rows { get; } = [];

		private string _LeftPath = string.Empty;
		public string LeftPath { get => _LeftPath; set => SetProperty(ref _LeftPath, value); }

		private string _RightPath = string.Empty;
		public string RightPath { get => _RightPath; set => SetProperty(ref _RightPath, value); }

		private bool _CompareContent;
		public bool CompareContent { get => _CompareContent; set => SetProperty(ref _CompareContent, value); }

		private bool _ShowOnlyDifferences = true;
		public bool ShowOnlyDifferences
		{
			get => _ShowOnlyDifferences;
			set
			{
				if (SetProperty(ref _ShowOnlyDifferences, value))
					FillEntries();
			}
		}

		private bool _IgnoreWhitespace;
		public bool IgnoreWhitespace { get => _IgnoreWhitespace; set => SetProperty(ref _IgnoreWhitespace, value); }

		private CompareMode _Mode;
		public CompareMode Mode
		{
			get => _Mode;
			private set
			{
				if (SetProperty(ref _Mode, value))
				{
					OnPropertyChanged(nameof(IsFolderMode));
					OnPropertyChanged(nameof(IsTextMode));
					OnPropertyChanged(nameof(IsImageMode));
				}
			}
		}

		public bool IsFolderMode
			=> Mode == CompareMode.Folders;

		public bool IsTextMode
			=> Mode == CompareMode.Text;

		public bool IsImageMode
			=> Mode == CompareMode.Image;

		private bool _CanGoBack;
		public bool CanGoBack { get => _CanGoBack; private set => SetProperty(ref _CanGoBack, value); }

		private ImageSource? _LeftImage;
		public ImageSource? LeftImage { get => _LeftImage; private set => SetProperty(ref _LeftImage, value); }

		private ImageSource? _RightImage;
		public ImageSource? RightImage { get => _RightImage; private set => SetProperty(ref _RightImage, value); }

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
		public string StatusText { get => _StatusText; private set => SetProperty(ref _StatusText, value); }

		/// <summary>Compares the two paths: folders when both are folders, files when both are files.</summary>
		public async Task RefreshAsync()
		{
			var left = LeftPath.Trim().Trim('"');
			var right = RightPath.Trim().Trim('"');
			_cancellation?.Cancel();
			_cancellation = new();
			var token = _cancellation.Token;

			ClearResults();
			if (left.Length == 0 || right.Length == 0)
				return;

			IsBusy = true;
			StatusText = Strings.CompareRunning.GetLocalizedResource();
			try
			{
				if (Directory.Exists(left) && Directory.Exists(right))
					await CompareFoldersAsync(left, right, token);
				else if (File.Exists(left) && File.Exists(right))
					await CompareFilesAsync(left, right, token);
				else
					StatusText = Strings.CompareInvalidPaths.GetLocalizedResource();
			}
			catch (OperationCanceledException)
			{
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "Compare failed");
				StatusText = ex.Message;
			}
			finally
			{
				if (!token.IsCancellationRequested)
					IsBusy = false;
			}
		}

		/// <summary>Starts a new comparison from the selection; compares at once when both sides are known.</summary>
		public async Task StartAsync(string left, string? right)
		{
			_parentFolders = null;
			CanGoBack = false;
			LeftPath = left;
			RightPath = right ?? string.Empty;
			await RefreshAsync();
		}

		public async Task SwapAsync()
		{
			(LeftPath, RightPath) = (RightPath, LeftPath);
			await RefreshAsync();
		}

		/// <summary>Opens the two files of a folder entry, keeping the folders to come back to.</summary>
		public async Task OpenEntryAsync(CompareEntryItem item)
		{
			if (!item.CanOpen || !IsFolderMode)
				return;

			_parentFolders = (LeftPath, RightPath);
			LeftPath = System.IO.Path.Combine(LeftPath, item.Path);
			RightPath = System.IO.Path.Combine(RightPath, item.Path);
			await RefreshAsync();
			CanGoBack = true;
		}

		public async Task GoBackAsync()
		{
			if (_parentFolders is not { } parent)
				return;

			_parentFolders = null;
			CanGoBack = false;
			(LeftPath, RightPath) = parent;
			await RefreshAsync();
		}

		private async Task CompareFoldersAsync(string left, string right, CancellationToken token)
		{
			_folderResult = await FolderComparer.CompareAsync(left, right, new() { CompareContent = CompareContent }, token);
			token.ThrowIfCancellationRequested();
			Mode = CompareMode.Folders;
			FillEntries();
		}

		private void FillEntries()
		{
			Entries.Clear();
			foreach (var entry in _folderResult)
			{
				if (!ShowOnlyDifferences || entry.Status != CompareStatus.Same)
					Entries.Add(new(entry));
			}

			var differences = _folderResult.Count(entry => entry.Status != CompareStatus.Same);
			StatusText = Strings.CompareSummary.GetLocalizedFormatResource(_folderResult.Count, differences);
		}

		private async Task CompareFilesAsync(string left, string right, CancellationToken token)
		{
			if (IsImage(left) && IsImage(right))
			{
				Mode = CompareMode.Image;
				LeftImage = await LoadImageAsync(left);
				RightImage = await LoadImageAsync(right);
				StatusText = await GetIdentityTextAsync(left, right, token);
				return;
			}

			if (await IsTextAsync(left, token) && await IsTextAsync(right, token))
			{
				var ignoreWhitespace = IgnoreWhitespace;
				var rows = await Task.Run(async () =>
				{
					var l = TextDiff.SplitLines(await File.ReadAllTextAsync(left, token));
					var r = TextDiff.SplitLines(await File.ReadAllTextAsync(right, token));
					return TextDiff.ToSideBySide(TextDiff.Compute(l, r, ignoreWhitespace));
				}, token);
				token.ThrowIfCancellationRequested();

				Mode = CompareMode.Text;
				foreach (var row in rows)
					Rows.Add(new(row));

				var changes = rows.Count(row => row.IsChange);
				StatusText = changes == 0
					? Strings.CompareIdenticalFiles.GetLocalizedResource()
					: Strings.CompareChangedLines.GetLocalizedFormatResource(changes);
				return;
			}

			Mode = CompareMode.Binary;
			StatusText = await GetIdentityTextAsync(left, right, token);
		}

		private static async Task<string> GetIdentityTextAsync(string left, string right, CancellationToken token)
		{
			var same = await Task.Run(() => FolderComparer.HaveSameContent(left, right), token);
			var sizes = $"{new FileInfo(left).Length.ToSizeString()} / {new FileInfo(right).Length.ToSizeString()}";
			return (same ? Strings.CompareIdenticalFiles : Strings.CompareDifferentFiles).GetLocalizedResource() + "  (" + sizes + ")";
		}

		private static bool IsImage(string path)
			=> ImageExtensions.Contains(System.IO.Path.GetExtension(path));

		/// <summary>Text when small enough and without a NUL byte in its first 8 KB.</summary>
		private static async Task<bool> IsTextAsync(string path, CancellationToken token)
		{
			var info = new FileInfo(path);
			if (info.Length > MaxTextSize)
				return false;

			var buffer = new byte[8192];
			await using var stream = File.OpenRead(path);
			var read = await stream.ReadAsync(buffer, token);
			return Array.IndexOf(buffer, (byte)0, 0, read) < 0;
		}

		private static async Task<ImageSource?> LoadImageAsync(string path)
		{
			try
			{
				await using var stream = File.OpenRead(path);
				var bitmap = new BitmapImage();
				await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
				return bitmap;
			}
			catch (Exception ex)
			{
				App.Logger.LogInformation(ex, "Compare: image not loaded");
				return null;
			}
		}

		private void ClearResults()
		{
			Entries.Clear();
			Rows.Clear();
			_folderResult = [];
			LeftImage = null;
			RightImage = null;
			Mode = CompareMode.None;
			StatusText = string.Empty;
		}

		internal static string GetStatusText(CompareStatus status)
			=> (status switch
			{
				CompareStatus.Same => Strings.CompareStatusSame,
				CompareStatus.LeftOnly => Strings.CompareStatusLeftOnly,
				CompareStatus.RightOnly => Strings.CompareStatusRightOnly,
				CompareStatus.LeftNewer => Strings.CompareStatusLeftNewer,
				CompareStatus.RightNewer => Strings.CompareStatusRightNewer,
				CompareStatus.TypeMismatch => Strings.CompareStatusTypeMismatch,
				_ => Strings.CompareStatusDifferent,
			}).GetLocalizedResource();

		internal static Brush? GetStatusBrush(CompareStatus status)
			=> status switch
			{
				CompareStatus.Same => null,
				CompareStatus.LeftOnly or CompareStatus.LeftNewer => Resource("SystemFillColorCriticalBackgroundBrush"),
				CompareStatus.RightOnly or CompareStatus.RightNewer => Resource("SystemFillColorSuccessBackgroundBrush"),
				_ => Resource("SystemFillColorCautionBackgroundBrush"),
			};

		/// <param name="kind">Null for an empty cell (line missing on that side).</param>
		internal static Brush? GetDiffBrush(DiffKind? kind)
			=> kind switch
			{
				DiffKind.Removed => Resource("SystemFillColorCriticalBackgroundBrush"),
				DiffKind.Added => Resource("SystemFillColorSuccessBackgroundBrush"),
				null => Resource("SubtleFillColorSecondaryBrush"),
				_ => null,
			};

		private static Brush? Resource(string key)
			=> Application.Current.Resources.TryGetValue(key, out var value) ? value as Brush : null;

		public void Dispose()
		{
			_cancellation?.Cancel();
			_cancellation?.Dispose();
		}
	}

	public enum CompareMode
	{
		None,
		Folders,
		Text,
		Image,
		Binary,
	}
}
