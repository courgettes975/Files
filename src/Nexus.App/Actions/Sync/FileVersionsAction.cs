// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Services.Sync;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml.Controls;
using Nexus.Sync.Versioning;
using Windows.Storage;

namespace Files.App.Actions
{
	/// <summary>
	/// Lists the versions of the selected file kept by the NEXUS backups and restores one as a copy next to it.
	/// </summary>
	[GeneratedRichCommand]
	internal sealed partial class FileVersionsAction : ObservableObject, IAction
	{
		private readonly IContentPageContext context = Ioc.Default.GetRequiredService<IContentPageContext>();

		public string Label
			=> Strings.BackupFileVersions.GetLocalizedResource();

		public string Description
			=> Strings.BackupFileVersionsDescription.GetLocalizedResource();

		public ActionCategory Category
			=> ActionCategory.FileSystem;

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE81C");

		public bool IsExecutable
			=> context.SelectedItems.Count == 1 && context.SelectedItems[0].PrimaryItemAttribute == StorageItemTypes.File;

		public FileVersionsAction()
		{
			context.PropertyChanged += Context_PropertyChanged;
		}

		public async Task ExecuteAsync(object? parameter = null)
		{
			if (context.SelectedItem?.ItemPath is not { Length: > 0 } path || !SystemIO.File.Exists(path))
				return;

			var versions = await Task.Run(() => FindVersions(path));
			var list = new ListView
			{
				SelectionMode = ListViewSelectionMode.Single,
				MaxHeight = 360,
				ItemsSource = versions.Select(v => $"{v.Version.CreatedUtc.ToLocalTime():g}   {v.Version.Size.ToSizeString()}   ({v.JobName})").ToList(),
			};
			if (versions.Count > 0)
				list.SelectedIndex = versions.Count - 1;

			var dialog = new ContentDialog
			{
				Title = Strings.BackupFileVersions.GetLocalizedResource(),
				Content = versions.Count == 0 ? Strings.BackupNoFileVersion.GetLocalizedResource() : list,
				PrimaryButtonText = versions.Count == 0 ? string.Empty : Strings.BackupRestoreCopy.GetLocalizedResource(),
				CloseButtonText = Strings.Close.GetLocalizedResource(),
				DefaultButton = ContentDialogButton.Primary,
				XamlRoot = MainWindow.Instance.Content.XamlRoot
			};

			if (await dialog.TryShowAsync() != ContentDialogResult.Primary || list.SelectedIndex < 0)
				return;

			var chosen = versions[list.SelectedIndex];
			var folder = SystemIO.Path.GetDirectoryName(path)!;
			var copy = SystemIO.Path.Combine(folder, $"{SystemIO.Path.GetFileNameWithoutExtension(path)} ({chosen.Version.CreatedUtc.ToLocalTime():yyyy-MM-dd HH-mm}){SystemIO.Path.GetExtension(path)}");
			try
			{
				await Task.Run(() =>
				{
					SystemIO.File.Copy(chosen.StoredPath, copy, true);
					SystemIO.File.SetLastWriteTimeUtc(copy, chosen.Version.LastWriteUtc);
				});
			}
			catch (Exception ex) when (ex is SystemIO.IOException or UnauthorizedAccessException)
			{
				App.Logger.LogWarning(ex, "Could not restore a file version");
				await new ContentDialog
				{
					Title = Strings.BackupFileVersions.GetLocalizedResource(),
					Content = ex.Message,
					CloseButtonText = Strings.Close.GetLocalizedResource(),
					XamlRoot = MainWindow.Instance.Content.XamlRoot
				}.TryShowAsync();
			}
		}

		/// <summary>Versions of the file in every backup whose source contains it, oldest first.</summary>
		private static List<(string JobName, FileVersion Version, string StoredPath)> FindVersions(string path)
		{
			var result = new List<(string, FileVersion, string)>();
			foreach (var job in Ioc.Default.GetRequiredService<FolderSyncService>().Backups.Jobs)
			{
				var source = SystemIO.Path.GetFullPath(job.Source).TrimEnd('\\', '/') + "\\";
				if (!path.StartsWith(source, StringComparison.OrdinalIgnoreCase) || !SystemIO.Directory.Exists(job.Destination))
					continue;

				var relative = path[source.Length..];
				try
				{
					foreach (var version in VersionedBackup.GetFileVersions(job.Destination, relative))
						result.Add((job.Name.Length > 0 ? job.Name : job.Source, version, VersionedBackup.GetStoredPath(job.Destination, version, relative)));
				}
				catch (Exception ex) when (ex is SystemIO.IOException or UnauthorizedAccessException)
				{
					App.Logger.LogInformation(ex, "Could not read the versions of backup {Name}", job.Name);
				}
			}

			return result.OrderBy(v => v.Item2.CreatedUtc).ToList();
		}

		private void Context_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(IContentPageContext.SelectedItems) or nameof(IContentPageContext.HasSelection))
				OnPropertyChanged(nameof(IsExecutable));
		}
	}
}
