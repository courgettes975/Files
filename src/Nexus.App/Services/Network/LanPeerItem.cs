// Copyright (c) NEXUS
// Licensed under the MIT License.

using Nexus.Network;
using System.Collections.ObjectModel;
using System.Net;

namespace Files.App.Services.Network
{
	/// <summary>
	/// A computer running NEXUS on the local network, as shown in the network window.
	/// </summary>
	public sealed partial class LanPeerItem : ObservableObject
	{
		public LanPeerItem(Guid id, string displayName, string machineName)
		{
			Id = id;
			_DisplayName = displayName;
			_MachineName = machineName;
		}

		public Guid Id { get; }

		private string _DisplayName;
		public string DisplayName
		{
			get => _DisplayName;
			set
			{
				if (SetProperty(ref _DisplayName, value))
					OnPropertyChanged(nameof(Title));
			}
		}

		private string _MachineName;
		public string MachineName
		{
			get => _MachineName;
			set
			{
				if (SetProperty(ref _MachineName, value))
					OnPropertyChanged(nameof(Title));
			}
		}

		public string Title
			=> $"{DisplayName} ({MachineName})";

		private IPAddress? _Address;
		public IPAddress? Address
		{
			get => _Address;
			set => SetProperty(ref _Address, value);
		}

		private int _Port;
		public int Port
		{
			get => _Port;
			set => SetProperty(ref _Port, value);
		}

		private bool _IsOnline;
		public bool IsOnline
		{
			get => _IsOnline;
			set
			{
				if (SetProperty(ref _IsOnline, value))
					OnPropertyChanged(nameof(Status));
			}
		}

		private bool _IsPaired;
		public bool IsPaired
		{
			get => _IsPaired;
			set
			{
				if (SetProperty(ref _IsPaired, value))
					OnPropertyChanged(nameof(Status));
			}
		}

		private int _UnreadCount;
		public int UnreadCount
		{
			get => _UnreadCount;
			set
			{
				if (SetProperty(ref _UnreadCount, value))
					OnPropertyChanged(nameof(HasUnread));
			}
		}

		public bool HasUnread
			=> UnreadCount > 0;

		public string Status
			=> (IsOnline, IsPaired) switch
			{
				(true, true) => Strings.LanPeerPaired.GetLocalizedResource(),
				(true, false) => Strings.LanPeerNotPaired.GetLocalizedResource(),
				_ => Strings.LanPeerOffline.GetLocalizedResource(),
			};

		public ObservableCollection<LanChatLine> Messages { get; } = [];

		public PeerInfo? ToPeerInfo()
			=> Address is null || Port <= 0
				? null
				: new PeerInfo(Id, DisplayName, MachineName, Address, Port, DateTimeOffset.Now);
	}

	/// <summary>
	/// A line of the chat with a peer.
	/// </summary>
	public sealed record LanChatLine(string Author, string Text, DateTimeOffset Time, bool IsOwn)
	{
		public string Header
			=> $"{Author}  {Time.LocalDateTime:t}";
	}
}
