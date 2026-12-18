// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Services.Network;
using Files.App.Services.Sync;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Nexus.Network.Status;
using System.Collections.ObjectModel;
using System.Net.NetworkInformation;

namespace Files.App.ViewModels.Dashboard
{
	/// <summary>One drive card.</summary>
	public sealed partial class DriveStatusItem(string name) : ObservableObject
	{
		public string Name { get; } = name;

		private string _Title = string.Empty;
		public string Title { get => _Title; set => SetProperty(ref _Title, value); }

		private string _FreeText = string.Empty;
		public string FreeText { get => _FreeText; set => SetProperty(ref _FreeText, value); }

		private double _UsedPercent;
		public double UsedPercent { get => _UsedPercent; set => SetProperty(ref _UsedPercent, value); }

		/// <summary>More than 90 % used.</summary>
		private bool _IsLow;
		public bool IsLow { get => _IsLow; set => SetProperty(ref _IsLow, value); }
	}

	/// <summary>One network adapter, with its throughput since the last refresh.</summary>
	public sealed partial class AdapterStatusItem(string id) : ObservableObject
	{
		public string Id { get; } = id;

		public AdapterSample? Last { get; set; }

		private string _Name = string.Empty;
		public string Name { get => _Name; set => SetProperty(ref _Name, value); }

		private string _Glyph = "\uE839";
		public string Glyph { get => _Glyph; set => SetProperty(ref _Glyph, value); }

		private string _DetailText = string.Empty;
		public string DetailText { get => _DetailText; set => SetProperty(ref _DetailText, value); }

		private string _RateText = string.Empty;
		public string RateText { get => _RateText; set => SetProperty(ref _RateText, value); }
	}

	/// <summary>One saved sync or backup job.</summary>
	public sealed record JobStatusItem(string Name, string KindText, string LastText);

	/// <summary>
	/// Live view of the network, operations in progress and drives, refreshed every two seconds.
	/// </summary>
	public sealed partial class DashboardViewModel : ObservableObject, IDisposable
	{
		private readonly LanNetworkService _lan = Ioc.Default.GetRequiredService<LanNetworkService>();
		private readonly FolderSyncService _sync = Ioc.Default.GetRequiredService<FolderSyncService>();
		private readonly DispatcherQueue _dispatcher;
		private readonly DispatcherQueueTimer _timer;
		private bool _refreshing;

		public DashboardViewModel()
		{
			_dispatcher = DispatcherQueue.GetForCurrentThread();
			_timer = _dispatcher.CreateTimer();
			_timer.Interval = TimeSpan.FromSeconds(2);
			_timer.Tick += (_, _) => _ = RefreshAsync();
			_sync.Store.Changed += Jobs_Changed;
			_sync.Backups.Changed += Jobs_Changed;
			LoadJobs();
			_ = RefreshAsync();
			_timer.Start();
		}

		public StatusCenterViewModel StatusCenter { get; } = Ioc.Default.GetRequiredService<StatusCenterViewModel>();

		public ObservableCollection<DriveStatusItem> Drives { get; } = [];

		public ObservableCollection<AdapterStatusItem> Adapters { get; } = [];

		public ObservableCollection<JobStatusItem> Jobs { get; } = [];

		private string _LanText = string.Empty;
		public string LanText { get => _LanText; private set => SetProperty(ref _LanText, value); }

		private string _PeersText = string.Empty;
		public string PeersText { get => _PeersText; private set => SetProperty(ref _PeersText, value); }

		private string _RequestsText = string.Empty;
		public string RequestsText { get => _RequestsText; private set => SetProperty(ref _RequestsText, value); }

		private bool _HasRequests;
		public bool HasRequests { get => _HasRequests; private set => SetProperty(ref _HasRequests, value); }

		private bool _HasNoOperation;
		public bool HasNoOperation { get => _HasNoOperation; private set => SetProperty(ref _HasNoOperation, value); }

		private bool _HasNoJob;
		public bool HasNoJob { get => _HasNoJob; private set => SetProperty(ref _HasNoJob, value); }

		public async Task RefreshAsync()
		{
			if (_refreshing)
				return;

			_refreshing = true;
			try
			{
				// Drive and adapter queries can block on a sleeping disk or a network drive.
				var (drives, adapters) = await Task.Run(() => (SystemStatus.ReadDrives(), SystemStatus.ReadAdapters()));
				UpdateDrives(drives);
				UpdateAdapters(adapters);
				UpdateLan();
				HasNoOperation = !StatusCenter.HasAnyItem;
			}
			catch (Exception ex)
			{
				App.Logger.LogInformation(ex, "Dashboard refresh failed");
			}
			finally
			{
				_refreshing = false;
			}
		}

		private void UpdateDrives(IReadOnlyList<DriveUsage> drives)
		{
			Sync(Drives, drives.Select(d => d.Name).ToList(), name => new DriveStatusItem(name), item => item.Name);
			foreach (var drive in drives)
			{
				var item = Drives.First(d => d.Name == drive.Name);
				var letter = drive.Name.TrimEnd('\\');
				item.Title = drive.Label.Length > 0 ? $"{drive.Label} ({letter})" : letter;
				item.FreeText = Strings.DashboardDriveFree.GetLocalizedFormatResource(drive.FreeBytes.ToSizeString(), drive.TotalBytes.ToSizeString());
				item.UsedPercent = drive.UsedPercent;
				item.IsLow = drive.UsedPercent >= 90;
			}
		}

		private void UpdateAdapters(IReadOnlyList<AdapterSample> adapters)
		{
			Sync(Adapters, adapters.Select(a => a.Id).ToList(), id => new AdapterStatusItem(id), item => item.Id);
			foreach (var sample in adapters)
			{
				var item = Adapters.First(a => a.Id == sample.Id);
				item.Name = sample.Name;
				item.Glyph = sample.Kind is NetworkInterfaceType.Wireless80211 ? "\uE701" : "\uE839";
				var speed = sample.SpeedBitsPerSecond > 0 ? Strings.DashboardSpeed.GetLocalizedFormatResource(sample.SpeedBitsPerSecond / 1_000_000) : string.Empty;
				item.DetailText = string.Join("  ", sample.Addresses.Take(2).Append(speed).Where(s => s.Length > 0));
				if (item.Last is { } last)
				{
					var (received, sent) = SystemStatus.Rate(last, sample);
					item.RateText = Strings.DashboardRate.GetLocalizedFormatResource(((long)received).ToSizeString(), ((long)sent).ToSizeString());
				}

				item.Last = sample;
			}
		}

		private void UpdateLan()
		{
			LanText = _lan.IsRunning
				? Strings.DashboardLanRunning.GetLocalizedFormatResource(_lan.LocalName)
				: Strings.DashboardLanStopped.GetLocalizedResource();
			PeersText = _lan.IsRunning
				? Strings.DashboardPeers.GetLocalizedFormatResource(_lan.Peers.Count(p => p.IsOnline), _lan.Peers.Count(p => p.IsPaired))
				: string.Empty;
			HasRequests = _lan.PendingRequests.Count > 0;
			RequestsText = HasRequests ? Strings.DashboardRequests.GetLocalizedFormatResource(_lan.PendingRequests.Count) : string.Empty;
		}

		private void LoadJobs()
		{
			Jobs.Clear();
			foreach (var job in _sync.Store.Jobs)
			{
				var name = job.Name.Length > 0 ? job.Name : System.IO.Path.GetFileName(job.Left.TrimEnd('\\', '/'));
				Jobs.Add(new(name, Strings.DashboardSyncKind.GetLocalizedResource(), LastText(job.LastRunUtc, job.LastResult)));
			}

			foreach (var job in _sync.Backups.Jobs)
			{
				var name = job.Name.Length > 0 ? job.Name : System.IO.Path.GetFileName(job.Source.TrimEnd('\\', '/'));
				Jobs.Add(new(name, Strings.DashboardBackupKind.GetLocalizedResource(), LastText(job.LastRunUtc, job.LastResult)));
			}

			HasNoJob = Jobs.Count == 0;
		}

		private static string LastText(DateTime? lastRunUtc, string result)
			=> lastRunUtc is { } last ? $"{last.ToLocalTime():g} : {result}" : Strings.DashboardNever.GetLocalizedResource();

		private void Jobs_Changed(object? sender, EventArgs e)
			=> _dispatcher.TryEnqueue(LoadJobs);

		/// <summary>Keeps the items whose key is still there, in the new order, and adds the new ones.</summary>
		private static void Sync<T>(ObservableCollection<T> items, IReadOnlyList<string> keys, Func<string, T> create, Func<T, string> keyOf)
		{
			for (var i = items.Count - 1; i >= 0; i--)
			{
				if (!keys.Contains(keyOf(items[i])))
					items.RemoveAt(i);
			}

			for (var i = 0; i < keys.Count; i++)
			{
				var index = items.ToList().FindIndex(item => keyOf(item) == keys[i]);
				if (index < 0)
					items.Insert(i, create(keys[i]));
				else if (index != i)
					items.Move(index, i);
			}
		}

		public void Dispose()
		{
			_timer.Stop();
			_sync.Store.Changed -= Jobs_Changed;
			_sync.Backups.Changed -= Jobs_Changed;
		}
	}
}
