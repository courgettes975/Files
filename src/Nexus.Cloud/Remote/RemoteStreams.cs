// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Cloud.Remote;

internal static class RemoteStreams
{
	private const int BufferSize = 81920;

	public static async Task CopyAsync(Stream source, Stream destination, IProgress<long>? progress, CancellationToken cancellationToken)
	{
		var buffer = new byte[BufferSize];
		long total = 0;
		int read;
		while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
		{
			await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
			total += read;
			progress?.Report(total);
		}
	}

	public static IReadOnlyList<RemoteEntry> Sort(IEnumerable<RemoteEntry> entries)
		=> entries
			.OrderByDescending(entry => entry.IsDirectory)
			.ThenBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
			.ToList();
}
