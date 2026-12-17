// Copyright (c) NEXUS
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Nexus.Security.Vault
{
	/// <summary>
	/// One file stored in a vault. Path is relative to the vault root and uses '/'.
	/// </summary>
	public sealed record VaultEntry(string Id, string Path, long Size, DateTimeOffset Modified, DateTimeOffset Added)
	{
		[JsonIgnore]
		public string Name
			=> Path[(Path.LastIndexOf('/') + 1)..];

		[JsonIgnore]
		public string Folder
			=> Path.LastIndexOf('/') is var i and > 0 ? Path[..i] : string.Empty;
	}

	/// <summary>
	/// Plain header of a vault (vault.json). It holds no secret: the master key is wrapped with the password key.
	/// </summary>
	public sealed class VaultHeader
	{
		public int Format { get; set; } = 1;

		public string Kdf { get; set; } = "PBKDF2-SHA256";

		public int Iterations { get; set; }

		public string Salt { get; set; } = string.Empty;

		public string KeyNonce { get; set; } = string.Empty;

		public string WrappedKey { get; set; } = string.Empty;

		public string KeyTag { get; set; } = string.Empty;
	}

	/// <summary>
	/// Wrong password, or a header that was changed.
	/// </summary>
	public sealed class VaultPasswordException() : Exception("Wrong vault password.");

	/// <summary>
	/// Encrypted data that fails authentication: changed, truncated or not from this vault.
	/// </summary>
	public sealed class VaultCorruptedException(string message) : Exception(message);

	[JsonSourceGenerationOptions(WriteIndented = true)]
	[JsonSerializable(typeof(VaultHeader))]
	[JsonSerializable(typeof(List<VaultEntry>))]
	internal sealed partial class VaultJsonContext : JsonSerializerContext
	{
	}
}
