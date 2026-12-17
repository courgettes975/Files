// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Cloud.Remote;

/// <summary>
/// Protocol of a remote connection.
/// </summary>
public enum RemoteProtocol
{
	Ftp = 0,
	/// <summary>FTP with explicit TLS (FTPES).</summary>
	Ftps = 1,
	Sftp = 2,
	WebDav = 3,
	/// <summary>WebDAV over HTTPS.</summary>
	WebDavs = 4,
}

public static class RemoteProtocols
{
	public static int DefaultPort(RemoteProtocol protocol) => protocol switch
	{
		RemoteProtocol.Ftp or RemoteProtocol.Ftps => 21,
		RemoteProtocol.Sftp => 22,
		RemoteProtocol.WebDav => 80,
		_ => 443,
	};

	public static string DisplayName(RemoteProtocol protocol) => protocol switch
	{
		RemoteProtocol.Ftp => "FTP",
		RemoteProtocol.Ftps => "FTPS",
		RemoteProtocol.Sftp => "SFTP",
		RemoteProtocol.WebDav => "WebDAV",
		_ => "WebDAV (HTTPS)",
	};

	/// <summary>True when the protocol sends the password in clear text.</summary>
	public static bool IsUnencrypted(RemoteProtocol protocol)
		=> protocol is RemoteProtocol.Ftp or RemoteProtocol.WebDav;
}
