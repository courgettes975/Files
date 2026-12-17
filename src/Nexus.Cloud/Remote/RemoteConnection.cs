// Copyright (c) NEXUS
// Licensed under the MIT License.

namespace Nexus.Cloud.Remote;

/// <summary>
/// A saved remote connection. The password is not part of it: the app keeps it in the Windows credential store.
/// </summary>
public sealed record RemoteConnection
{
	public string Id { get; init; } = Guid.NewGuid().ToString("N");

	public string Name { get; init; } = string.Empty;

	public RemoteProtocol Protocol { get; init; }

	public string Host { get; init; } = string.Empty;

	/// <summary>0 for the protocol's default port.</summary>
	public int Port { get; init; }

	public string UserName { get; init; } = string.Empty;

	/// <summary>Folder opened after connecting.</summary>
	public string StartPath { get; init; } = "/";

	/// <summary>Server key or certificate fingerprint accepted by the user, for keys that no authority vouches for.</summary>
	public string? TrustedFingerprint { get; init; }

	public int EffectivePort
		=> Port > 0 ? Port : RemoteProtocols.DefaultPort(Protocol);

	public string Title
		=> string.IsNullOrWhiteSpace(Name) ? Host : Name;

	public string Summary
		=> string.IsNullOrEmpty(UserName)
			? $"{RemoteProtocols.DisplayName(Protocol)} - {Host}:{EffectivePort}"
			: $"{RemoteProtocols.DisplayName(Protocol)} - {UserName}@{Host}:{EffectivePort}";
}
