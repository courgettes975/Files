// Copyright (c) NEXUS
// Licensed under the MIT License.

using Renci.SshNet;
using Renci.SshNet.Sftp;

namespace Nexus.Cloud.Remote;

/// <summary>
/// SFTP through SSH.NET. The server key is checked against the fingerprint the user accepted.
/// </summary>
public sealed class SftpRemoteFileSystem : IRemoteFileSystem
{
	private readonly SftpClient _client;
	private readonly RemoteTrustGate _trust;

	public SftpRemoteFileSystem(RemoteConnection connection, string? password, RemoteTrustPrompt? trustPrompt)
	{
		Connection = connection;
		_trust = new RemoteTrustGate(connection, trustPrompt);

		var keyboard = new KeyboardInteractiveAuthenticationMethod(connection.UserName);
		keyboard.AuthenticationPrompt += (_, e) =>
		{
			foreach (var prompt in e.Prompts)
				prompt.Response = password ?? string.Empty;
		};

		var info = new ConnectionInfo(
			connection.Host,
			connection.EffectivePort,
			connection.UserName,
			new PasswordAuthenticationMethod(connection.UserName, password ?? string.Empty),
			keyboard)
		{
			Timeout = TimeSpan.FromSeconds(20),
		};

		_client = new SftpClient(info);
		_client.HostKeyReceived += (_, e) => e.CanTrust = _trust.Check("SHA256:" + e.FingerPrintSHA256, trustedBySystem: false);
	}

	public RemoteConnection Connection { get; }

	public string? NewTrustedFingerprint
		=> _trust.NewTrustedFingerprint;

	public Task ConnectAsync(CancellationToken cancellationToken = default)
		=> _client.ConnectAsync(cancellationToken);

	public async Task<IReadOnlyList<RemoteEntry>> ListAsync(string path, CancellationToken cancellationToken = default)
	{
		var folder = RemotePath.Normalize(path);
		var entries = new List<RemoteEntry>();
		await foreach (var file in _client.ListDirectoryAsync(folder, cancellationToken).ConfigureAwait(false))
		{
			if (file.Name is "." or "..")
				continue;

			var isDirectory = file.IsDirectory || (file.IsSymbolicLink && IsDirectoryLink(file));
			entries.Add(new RemoteEntry(
				file.Name,
				RemotePath.Combine(folder, file.Name),
				isDirectory,
				isDirectory ? -1 : file.Length,
				new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero)));
		}

		return RemoteStreams.Sort(entries);
	}

	public async Task DownloadAsync(string remotePath, Stream destination, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
	{
		await using var source = await _client.OpenAsync(RemotePath.Normalize(remotePath), FileMode.Open, FileAccess.Read, cancellationToken).ConfigureAwait(false);
		await RemoteStreams.CopyAsync(source, destination, progress, cancellationToken).ConfigureAwait(false);
	}

	public async Task UploadAsync(Stream source, string remotePath, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
	{
		await using var destination = await _client.OpenAsync(RemotePath.Normalize(remotePath), FileMode.Create, FileAccess.Write, cancellationToken).ConfigureAwait(false);
		await RemoteStreams.CopyAsync(source, destination, progress, cancellationToken).ConfigureAwait(false);
	}

	public Task CreateDirectoryAsync(string path, CancellationToken cancellationToken = default)
		=> _client.CreateDirectoryAsync(RemotePath.Normalize(path), cancellationToken);

	public async Task DeleteAsync(RemoteEntry entry, CancellationToken cancellationToken = default)
	{
		if (!entry.IsDirectory)
		{
			await _client.DeleteFileAsync(entry.Path, cancellationToken).ConfigureAwait(false);
			return;
		}

		// SFTP only removes empty folders.
		foreach (var child in await ListAsync(entry.Path, cancellationToken).ConfigureAwait(false))
			await DeleteAsync(child, cancellationToken).ConfigureAwait(false);

		await _client.DeleteDirectoryAsync(entry.Path, cancellationToken).ConfigureAwait(false);
	}

	public Task RenameAsync(string path, string newPath, CancellationToken cancellationToken = default)
		=> _client.RenameFileAsync(RemotePath.Normalize(path), RemotePath.Normalize(newPath), cancellationToken);

	public ValueTask DisposeAsync()
	{
		try
		{
			if (_client.IsConnected)
				_client.Disconnect();
		}
		catch (Exception)
		{
			// The server may already have closed the connection.
		}

		_client.Dispose();
		return ValueTask.CompletedTask;
	}

	private bool IsDirectoryLink(ISftpFile file)
	{
		try
		{
			return _client.GetAttributes(file.FullName).IsDirectory;
		}
		catch (Exception)
		{
			return false;
		}
	}
}
