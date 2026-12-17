// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Net.NetworkInformation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nexus.Network.Status;

namespace Nexus.Network.Tests;

[TestClass]
public sealed class SystemStatusTests
{
	[TestMethod]
	public void ComputesRateAndIgnoresCounterReset()
	{
		var start = DateTimeOffset.UtcNow;
		var first = new AdapterSample("a", "Ethernet", NetworkInterfaceType.Ethernet, 1_000_000_000, ["192.168.1.2"], 1_000, 500, start);
		var second = first with { BytesReceived = 5_000, BytesSent = 1_500, Time = start.AddSeconds(2) };

		var (received, sent) = SystemStatus.Rate(first, second);
		Assert.AreEqual(2_000, received);
		Assert.AreEqual(500, sent);

		var reset = second with { BytesReceived = 10, BytesSent = 10, Time = start.AddSeconds(4) };
		Assert.AreEqual((0d, 0d), SystemStatus.Rate(second, reset));
		Assert.AreEqual((0d, 0d), SystemStatus.Rate(second, second));
	}

	[TestMethod]
	public void ComputesDriveUsage()
	{
		var drive = new DriveUsage("C:\\", "Systeme", DriveType.Fixed, 1_000, 250);
		Assert.AreEqual(750, drive.UsedBytes);
		Assert.AreEqual(75, drive.UsedPercent);
		Assert.AreEqual(0, new DriveUsage("X:\\", string.Empty, DriveType.Network, 0, 0).UsedPercent);
	}

	[TestMethod]
	public void ReadsAdaptersAndDrivesWithoutLoopback()
	{
		Assert.IsFalse(SystemStatus.ReadAdapters().Any(a => a.Kind == NetworkInterfaceType.Loopback));
		Assert.IsTrue(SystemStatus.ReadDrives().All(d => d.TotalBytes > 0));
	}
}
