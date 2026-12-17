// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Nexus.Network.Status;

/// <summary>Counters of one active network adapter at a point in time.</summary>
public sealed record AdapterSample(
	string Id,
	string Name,
	NetworkInterfaceType Kind,
	long SpeedBitsPerSecond,
	IReadOnlyList<string> Addresses,
	long BytesReceived,
	long BytesSent,
	DateTimeOffset Time);

/// <summary>Space of one ready drive.</summary>
public sealed record DriveUsage(string Name, string Label, DriveType Kind, long TotalBytes, long FreeBytes)
{
	public long UsedBytes
		=> Math.Max(0, TotalBytes - FreeBytes);

	/// <summary>Used space, 0 to 100.</summary>
	public double UsedPercent
		=> TotalBytes <= 0 ? 0 : Math.Clamp(UsedBytes * 100d / TotalBytes, 0, 100);
}

/// <summary>Snapshots for the dashboard: network adapters and drives.</summary>
public static class SystemStatus
{
	/// <summary>Adapters that are up, without loopback and tunnels.</summary>
	public static IReadOnlyList<AdapterSample> ReadAdapters()
	{
		var now = DateTimeOffset.UtcNow;
		var result = new List<AdapterSample>();
		NetworkInterface[] adapters;
		try
		{
			adapters = NetworkInterface.GetAllNetworkInterfaces();
		}
		catch (NetworkInformationException)
		{
			return result;
		}

		foreach (var adapter in adapters)
		{
			if (adapter.OperationalStatus != OperationalStatus.Up
				|| adapter.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
				continue;

			try
			{
				var properties = adapter.GetIPProperties();
				var addresses = properties.UnicastAddresses
					.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork
						|| a.Address.AddressFamily == AddressFamily.InterNetworkV6 && !a.Address.IsIPv6LinkLocal)
					.OrderBy(a => a.Address.AddressFamily == AddressFamily.InterNetwork ? 0 : 1)
					.Select(a => a.Address.ToString())
					.ToList();
				var statistics = adapter.GetIPStatistics();
				result.Add(new(adapter.Id, adapter.Name, adapter.NetworkInterfaceType, Math.Max(0, adapter.Speed), addresses, statistics.BytesReceived, statistics.BytesSent, now));
			}
			catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException)
			{
				// Adapter gone or counters not available: skip it.
			}
		}

		return result;
	}

	/// <summary>Bytes per second between two samples of the same adapter; 0 after a counter reset.</summary>
	public static (double ReceivedPerSecond, double SentPerSecond) Rate(AdapterSample previous, AdapterSample current)
	{
		var seconds = (current.Time - previous.Time).TotalSeconds;
		if (seconds <= 0)
			return (0, 0);

		return (Math.Max(0, current.BytesReceived - previous.BytesReceived) / seconds,
			Math.Max(0, current.BytesSent - previous.BytesSent) / seconds);
	}

	/// <summary>Ready drives with their size, in drive letter order.</summary>
	public static IReadOnlyList<DriveUsage> ReadDrives()
	{
		var result = new List<DriveUsage>();
		foreach (var drive in DriveInfo.GetDrives())
		{
			try
			{
				if (!drive.IsReady || drive.TotalSize <= 0)
					continue;

				result.Add(new(drive.Name, drive.VolumeLabel, drive.DriveType, drive.TotalSize, drive.AvailableFreeSpace));
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				// Disconnected network drive or locked volume.
			}
		}

		return result;
	}
}
