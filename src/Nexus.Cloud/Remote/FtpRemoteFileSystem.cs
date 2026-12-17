// Copyright (c) NEXUS
// Licensed under the MIT License.

using FluentFTP;
using System.Net;
using System.Net.Security;

namespace Nexus.Cloud.Remote;

/// <summary>
/// FTP and FTPS (explicit TLS) through FluentFTP.
/// </summary>
public sealed class FtpRemoteFileSystem : IRemoteFileSystem
{
	private readonly AsyncFtpClient _client;
	private readonly RemoteTrustGate _trust;

	public FtpRemoteFileSystem(RemoteConnection connection, string? password, RemoteTrustPrompt? trustPrompt)
	{
		Connection = connection;
		_trust = new RemoteTrustGate(connection, trustPrompt);

		var userName = string.IsNullOrEmpty(connection.UserName) ? "anonymous" : connection.UserName;
		_client = new AsyncFtpClient(connection.Host, new NetworkCredential(userName, password ?? string.Empty), connection.EffectivePort);
		_client.Config.EncryptionMode = connection.Protocol == RemoteProtocol.Ftps ? FtpEncryptionMode.Explicit : FtpEncryptionMode.None;
		_client.Config.ValidateAnyCertificate = false;
		_client.ValidateCertificate += (_, e) =>
			e.Accept = _trust.Check(RemoteTrustGate.CertificateFingerprint(e.Certificate), e.PolicyErrors == SslPolicyErrors.None);
	}

	public RemoteConnection Connection { get; }

	public string? NewTrustedFingerprint
		=> _trust.NewTrustedFingerprint;

	public Task ConnectAsync(CancellationToken cancellationToken = default)
		=> _client.Connect(cancellationToken);

	public async Task<IReadOnlyList<RemoteEntry>> ListAsync(string path, CancellationToken cancellationToken = default)
	{
		var folder = RemotePath.Normalize(path);
		var items = await _client.GetListing(folder, cancellationToken).ConfigureAwait(false);
		return RemoteStreams.Sort(items
			.Where(item => item.Name is not "." and not ".." && item.Type is FtpObjectType.File or FtpObjectType.Directory or FtpObjectType.Link)
			.Select(item => new RemoteEntry(
				item.Name,
				RemotePath.Combine(folder, item.Name),
				item.Type == FtpObjectType.Directory || (item.Type == FtpObjectType.Link && item.LinkObject?.Type == FtpObjectType.Directory),
				item.Type == FtpObjectType.Directory ? -1 : item.Size,
				item.Modified == DateTime.MinValue ? null : new DateTimeOffset(DateTime.SpecifyKind(item.Modified, DateTimeKind.Utc)))));
	}

	public async Task DownloadAsync(string remotePath, Stream destination, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
	{
		var ok = await _client.DownloadStream(destination, RemotePath.Normalize(remotePath), 0, ToFtpProgress(progress), cancellationToken).ConfigureAwait(false);
		if (!ok)
			throw new IOException($"Download failed: {remotePath}");
	}

	public async Task UploadAsync(Stream source, string remotePath, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
	{
		var status = await _client.UploadStream(source, RemotePath.Normalize(remotePath), FtpRemoteExists.Overwrite, false, ToFtpProgress(progress), cancellationToken).ConfigureAwait(false);
		if (status == FtpStatus.Failed)
			throw new IOException($"Upload failed: {remotePath}");
	}

	public Task CreateDirectoryAsync(string path, CancellationToken cancellationToken = default)
		=> _client.CreateDirectory(RemotePath.Normalize(path), cancellationToken);

	public Task DeleteAsync(RemoteEntry entry, CancellationToken cancellationToken = default)
		=> entry.IsDirectory
			? _client.DeleteDirectory(entry.Path, cancellationToken)
			: _client.DeleteFile(entry.Path, cancellationToken);

	public Task RenameAsync(string path, string newPath, CancellationToken cancellationToken = default)
		=> _client.Rename(RemotePath.Normalize(path), RemotePath.Normalize(newPath), cancellationToken);

	public async ValueTask DisposeAsync()
	{
		try
		{
			if (_client.IsConnected)
				await _client.Disconnect().ConfigureAwait(false);
		}
		catch (Exception)
		{
			// The server may already have closed the connection.
		}

		await _client.DisposeAsync().ConfigureAwait(false);
	}

	private static ByteProgress? ToFtpProgress(IProgress<long>? progress)
		=> progress is null ? null : new ByteProgress(progress);

	private sealed class ByteProgress(IProgress<long> progress) : IProgress<FtpProgress>
	{
		public void Report(FtpProgress value)
			=> progress.Report(value.TransferredBytes);
	}
}
