// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Cloud.Remote;

public static class RemoteFileSystemFactory
{
	/// <summary>Creates a client for the connection; call <see cref="IRemoteFileSystem.ConnectAsync"/> before using it.</summary>
	public static IRemoteFileSystem Create(RemoteConnection connection, string? password, RemoteTrustPrompt? trustPrompt)
		=> connection.Protocol switch
		{
			RemoteProtocol.Ftp or RemoteProtocol.Ftps => new FtpRemoteFileSystem(connection, password, trustPrompt),
			RemoteProtocol.Sftp => new SftpRemoteFileSystem(connection, password, trustPrompt),
			_ => new WebDavRemoteFileSystem(connection, password, trustPrompt),
		};
}
