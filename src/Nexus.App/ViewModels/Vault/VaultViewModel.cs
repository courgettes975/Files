// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Nexus.Security.Vault;
using System.Collections.ObjectModel;
using System.IO;
using Windows.Storage;
using Windows.System;

namespace Files.App.ViewModels.Vault
{
	/// <summary>A file of the unlocked vault.</summary>
	public sealed class VaultEntryItem(VaultEntry entry)
	{
		public VaultEntry Entry { get; } = entry;

		public string Name
			=> Entry.Name;

		public string FolderText
			=> Entry.Folder;

		public string SizeText
			=> Entry.Size.ToSizeString();

		public string DateText
			=> Entry.Modified.ToLocalTime().ToString("g");
	}

	/// <summary>
	/// View model of the encrypted vault window: create or unlock a vault, then add, open, extract, rename and remove files.
	/// </summary>
	public sealed partial class VaultViewModel : ObservableObject, IDisposable
	{
		private const string LastFolderKey = "NEXUS.Vault.LastFolder";
		private static readonly TimeSpan AutoLockDelay = TimeSpan.FromMinutes(10);
		private static readonly string TempRoot = Path.Combine(Path.GetTempPath(), "NEXUS-Vault");

		private readonly DispatcherTimer _autoLock = new() { Interval = AutoLockDelay };
		private readonly List<string> _pending = [];
		private EncryptedVault? _vault;
		private string? _tempFolder;

		public VaultViewModel()
		{
			_autoLock.Tick += (_, _) => Lock();
			if (ApplicationData.Current.LocalSettings.Values[LastFolderKey] is string last)
				_VaultFolder = last;
		}

		public ObservableCollection<VaultEntryItem> Entries { get; } = [];

		private string _VaultFolder = string.Empty;
		public string VaultFolder
		{
			get => _VaultFolder;
			set
			{
				if (SetProperty(ref _VaultFolder, value))
				{
					OnPropertyChanged(nameof(IsExistingVault));
					OnPropertyChanged(nameof(IsNewVault));
					OnPropertyChanged(nameof(UnlockButtonText));
				}
			}
		}

		/// <summary>True when the chosen folder already holds a vault (unlock), false for a new one (create).</summary>
		public bool IsExistingVault
			=> !string.IsNullOrWhiteSpace(VaultFolder) && EncryptedVault.IsVault(VaultFolder);

		public bool IsNewVault
			=> !string.IsNullOrWhiteSpace(VaultFolder) && !IsExistingVault;

		public string UnlockButtonText
			=> IsNewVault ? Strings.VaultCreate.GetLocalizedResource() : Strings.VaultUnlock.GetLocalizedResource();

		private bool _IsUnlocked;
		public bool IsUnlocked
		{
			get => _IsUnlocked;
			private set
			{
				if (SetProperty(ref _IsUnlocked, value))
				{
					OnPropertyChanged(nameof(IsLocked));
					OnPropertyChanged(nameof(IsExistingVault));
					OnPropertyChanged(nameof(IsNewVault));
					OnPropertyChanged(nameof(UnlockButtonText));
				}
			}
		}

		public bool IsLocked
			=> !IsUnlocked;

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
		public string StatusText { get => _StatusText; set => SetProperty(ref _StatusText, value); }

		private string _Filter = string.Empty;
		public string Filter
		{
			get => _Filter;
			set
			{
				if (SetProperty(ref _Filter, value))
					Refresh();
			}
		}

		/// <summary>Files or folders to add once the vault is unlocked.</summary>
		public async Task QueueAsync(IEnumerable<string> paths)
		{
			_pending.AddRange(paths);
			if (IsUnlocked)
				await AddPendingAsync();
			else if (_pending.Count > 0)
				StatusText = string.Format(Strings.VaultPendingItems.GetLocalizedResource(), _pending.Count);
		}

		public async Task<bool> UnlockOrCreateAsync(string password, string confirmation)
		{
			if (IsBusy || string.IsNullOrWhiteSpace(VaultFolder))
				return false;

			if (string.IsNullOrEmpty(password))
			{
				StatusText = Strings.VaultPasswordEmpty.GetLocalizedResource();
				return false;
			}

			var folder = VaultFolder;
			var create = !EncryptedVault.IsVault(folder);
			if (create && password != confirmation)
			{
				StatusText = Strings.VaultPasswordMismatch.GetLocalizedResource();
				return false;
			}

			IsBusy = true;
			StatusText = Strings.VaultUnlocking.GetLocalizedResource();
			try
			{
				_vault = await Task.Run(() => create ? EncryptedVault.Create(folder, password) : EncryptedVault.Open(folder, password));
				ApplicationData.Current.LocalSettings.Values[LastFolderKey] = folder;
				IsUnlocked = true;
				CleanTempFolders();
				Refresh();
				StatusText = string.Format(Strings.VaultUnlocked.GetLocalizedResource(), _vault.Entries.Count);
				Touch();
				if (_pending.Count > 0)
				{
					IsBusy = false;
					await AddPendingAsync();
				}

				return true;
			}
			catch (VaultPasswordException)
			{
				StatusText = Strings.VaultWrongPassword.GetLocalizedResource();
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or VaultCorruptedException or ArgumentException)
			{
				App.Logger.LogInformation(ex, "Vault could not be opened");
				StatusText = string.Format(Strings.VaultError.GetLocalizedResource(), ex.Message);
			}
			finally
			{
				IsBusy = false;
			}

			return false;
		}

		public void Lock()
		{
			_autoLock.Stop();
			_vault?.Dispose();
			_vault = null;
			Entries.Clear();
			IsUnlocked = false;
			CleanTempFolders();
			StatusText = Strings.VaultLocked.GetLocalizedResource();
		}

		public async Task AddAsync(IEnumerable<string> paths, string vaultFolder)
		{
			if (_vault is not { } vault || IsBusy)
				return;

			Touch();
			IsBusy = true;
			var count = 0;
			try
			{
				foreach (var path in paths)
				{
					StatusText = string.Format(Strings.VaultAdding.GetLocalizedResource(), Path.GetFileName(path));
					if (Directory.Exists(path))
						count += (await Task.Run(() => vault.AddFolderAsync(path, vaultFolder))).Count;
					else if (File.Exists(path))
					{
						var target = string.IsNullOrEmpty(vaultFolder) ? Path.GetFileName(path) : $"{vaultFolder}/{Path.GetFileName(path)}";
						await Task.Run(() => vault.AddFileAsync(path, target));
						count++;
					}
				}

				StatusText = string.Format(Strings.VaultAdded.GetLocalizedResource(), count);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
			{
				App.Logger.LogInformation(ex, "Vault could not add a file");
				StatusText = string.Format(Strings.VaultError.GetLocalizedResource(), ex.Message);
			}
			finally
			{
				IsBusy = false;
				Refresh();
			}
		}

		public async Task ExtractAsync(IReadOnlyList<VaultEntryItem> items, string destination)
		{
			if (_vault is not { } vault || IsBusy || items.Count == 0)
				return;

			Touch();
			IsBusy = true;
			try
			{
				foreach (var item in items)
				{
					StatusText = string.Format(Strings.VaultExtracting.GetLocalizedResource(), item.Name);
					await Task.Run(() => vault.ExtractAsync(item.Entry, UniquePath(Path.Combine(destination, item.Name))));
				}

				StatusText = string.Format(Strings.VaultExtracted.GetLocalizedResource(), items.Count, destination);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or VaultCorruptedException)
			{
				App.Logger.LogInformation(ex, "Vault could not extract a file");
				StatusText = string.Format(Strings.VaultError.GetLocalizedResource(), ex.Message);
			}
			finally
			{
				IsBusy = false;
			}
		}

		/// <summary>Decrypts a file to a private temporary folder, deleted when the vault locks, and opens it.</summary>
		public async Task OpenAsync(VaultEntryItem item)
		{
			if (_vault is not { } vault || IsBusy)
				return;

			Touch();
			IsBusy = true;
			try
			{
				_tempFolder ??= Path.Combine(TempRoot, Guid.NewGuid().ToString("N"));
				var path = Path.Combine(_tempFolder, item.Entry.Id, item.Name);
				if (!File.Exists(path))
					await Task.Run(() => vault.ExtractAsync(item.Entry, path));

				var file = await StorageFile.GetFileFromPathAsync(path);
				await Launcher.LaunchFileAsync(file);
				StatusText = Strings.VaultOpenedTemp.GetLocalizedResource();
			}
			catch (Exception ex)
			{
				App.Logger.LogInformation(ex, "Vault could not open a file");
				StatusText = string.Format(Strings.VaultError.GetLocalizedResource(), ex.Message);
			}
			finally
			{
				IsBusy = false;
			}
		}

		public void Remove(IReadOnlyList<VaultEntryItem> items)
		{
			if (_vault is not { } vault || IsBusy)
				return;

			Touch();
			foreach (var item in items)
				vault.Remove(item.Entry);

			StatusText = string.Format(Strings.VaultRemoved.GetLocalizedResource(), items.Count);
			Refresh();
		}

		public void Rename(VaultEntryItem item, string newName)
		{
			if (_vault is not { } vault || IsBusy || string.IsNullOrWhiteSpace(newName))
				return;

			Touch();
			try
			{
				var folder = item.Entry.Folder;
				vault.Rename(item.Entry, string.IsNullOrEmpty(folder) ? newName.Trim() : $"{folder}/{newName.Trim()}");
				Refresh();
			}
			catch (Exception ex) when (ex is IOException or ArgumentException)
			{
				StatusText = string.Format(Strings.VaultError.GetLocalizedResource(), ex.Message);
			}
		}

		public async Task ChangePasswordAsync(string current, string next, string confirmation)
		{
			if (_vault is not { } vault || IsBusy)
				return;

			if (string.IsNullOrEmpty(next) || next != confirmation)
			{
				StatusText = Strings.VaultPasswordMismatch.GetLocalizedResource();
				return;
			}

			Touch();
			IsBusy = true;
			try
			{
				await Task.Run(() => vault.ChangePassword(current, next));
				StatusText = Strings.VaultPasswordChanged.GetLocalizedResource();
			}
			catch (VaultPasswordException)
			{
				StatusText = Strings.VaultWrongPassword.GetLocalizedResource();
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				StatusText = string.Format(Strings.VaultError.GetLocalizedResource(), ex.Message);
			}
			finally
			{
				IsBusy = false;
			}
		}

		/// <summary>Restarts the auto-lock delay after user activity.</summary>
		public void Touch()
		{
			if (!IsUnlocked)
				return;

			_autoLock.Stop();
			_autoLock.Start();
		}

		public void Dispose()
			=> Lock();

		private async Task AddPendingAsync()
		{
			var items = _pending.ToList();
			_pending.Clear();
			await AddAsync(items, string.Empty);
		}

		private void Refresh()
		{
			Entries.Clear();
			if (_vault is null)
				return;

			foreach (var entry in _vault.Entries)
			{
				if (string.IsNullOrWhiteSpace(Filter) || entry.Path.Contains(Filter.Trim(), StringComparison.OrdinalIgnoreCase))
					Entries.Add(new VaultEntryItem(entry));
			}
		}

		private void CleanTempFolders()
		{
			_tempFolder = null;
			try
			{
				if (Directory.Exists(TempRoot))
					Directory.Delete(TempRoot, true);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				// A file still open in another app; it is removed at the next lock.
				App.Logger.LogInformation(ex, "Vault temporary files are still in use");
			}
		}

		private static string UniquePath(string path)
		{
			if (!File.Exists(path))
				return path;

			var folder = Path.GetDirectoryName(path)!;
			var name = Path.GetFileNameWithoutExtension(path);
			var extension = Path.GetExtension(path);
			for (var i = 2; ; i++)
			{
				var candidate = Path.Combine(folder, $"{name} ({i}){extension}");
				if (!File.Exists(candidate))
					return candidate;
			}
		}
	}
}
