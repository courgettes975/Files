// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Cloud.Remote;

/// <summary>
/// An open connection to a FTP, SFTP or WebDAV server.
/// </summary>
public interface IRemoteFileSystem : IAsyncDisposable
{
	RemoteConnection Connection { get; }

	/// <summary>Server key or certificate accepted by the user while connecting, or null.</summary>
	string? NewTrustedFingerprint { get; }

	Task ConnectAsync(CancellationToken cancellationToken = default);

	/// <summary>Lists a folder, folders first then by name.</summary>
	Task<IReadOnlyList<RemoteEntry>> ListAsync(string path, CancellationToken cancellationToken = default);

	/// <param name="progress">Receives the number of bytes copied so far.</param>
	Task DownloadAsync(string remotePath, Stream destination, IProgress<long>? progress = null, CancellationToken cancellationToken = default);

	/// <summary>Writes a file, replacing an existing one.</summary>
	/// <param name="progress">Receives the number of bytes copied so far.</param>
	Task UploadAsync(Stream source, string remotePath, IProgress<long>? progress = null, CancellationToken cancellationToken = default);

	Task CreateDirectoryAsync(string path, CancellationToken cancellationToken = default);

	/// <summary>Deletes a file, or a folder with its content.</summary>
	Task DeleteAsync(RemoteEntry entry, CancellationToken cancellationToken = default);

	Task RenameAsync(string path, string newPath, CancellationToken cancellationToken = default);
}
