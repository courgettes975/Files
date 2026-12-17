// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nexus.Network.Security;

/// <summary>
/// Persistent state of this computer on the LAN: identity, certificate and paired peers.
/// Stored as files in a folder the app owns, readable only by the current user.
/// </summary>
public sealed class LanProfile : IDisposable
{
	private const string ProfileFileName = "profile.json";
	private const string CertificateFileName = "certificate.pfx";
	private const string TrustFileName = "trusted-peers.json";

	private readonly string _folder;
	private readonly Lock _saveLock = new();

	private LanProfile(string folder, ProfileData data, X509Certificate2 certificate, InMemoryTrustStore trustStore)
	{
		_folder = folder;
		Data = data;
		Certificate = certificate;
		TrustStore = trustStore;
		TrustStore.Changed += (_, _) => SaveTrustStore();
	}

	public Guid Id
		=> Data.Id;

	/// <summary>Whether the network features start with the app.</summary>
	public bool IsEnabled
	{
		get => Data.IsEnabled;
		set
		{
			if (Data.IsEnabled == value)
				return;

			Data.IsEnabled = value;
			SaveProfile();
		}
	}

	public X509Certificate2 Certificate { get; }

	public InMemoryTrustStore TrustStore { get; }

	internal ProfileData Data { get; }

	/// <summary>Loads the profile from <paramref name="folder"/>, creating what is missing.</summary>
	public static LanProfile LoadOrCreate(string folder)
	{
		Directory.CreateDirectory(folder);

		var profilePath = Path.Combine(folder, ProfileFileName);
		var data = TryRead(profilePath, LanProfileJsonContext.Default.ProfileData);
		var isNew = data is null || data.Id == Guid.Empty;
		if (isNew)
			data = new ProfileData { Id = Guid.NewGuid() };

		var certificatePath = Path.Combine(folder, CertificateFileName);
		X509Certificate2? certificate = null;
		if (!isNew && File.Exists(certificatePath))
		{
			try
			{
				certificate = NodeCertificate.Load(File.ReadAllBytes(certificatePath));
			}
			catch (System.Security.Cryptography.CryptographicException)
			{
				certificate = null;
			}
		}

		var trustedPeers = TryRead(Path.Combine(folder, TrustFileName), LanProfileJsonContext.Default.ListTrustedPeer) ?? [];
		if (certificate is null)
		{
			// A new certificate invalidates the pairings made with the previous one
			certificate = NodeCertificate.Create(data!.Id);
			WriteAtomically(certificatePath, NodeCertificate.Export(certificate));
			trustedPeers = [];
		}

		var profile = new LanProfile(folder, data!, certificate, new InMemoryTrustStore(trustedPeers));
		profile.SaveProfile();
		profile.SaveTrustStore();
		return profile;
	}

	public LocalIdentity CreateIdentity()
		=> LocalIdentity.CreateDefault(Id);

	public void Dispose()
		=> Certificate.Dispose();

	private void SaveProfile()
	{
		lock (_saveLock)
			WriteAtomically(Path.Combine(_folder, ProfileFileName), JsonSerializer.SerializeToUtf8Bytes(Data, LanProfileJsonContext.Default.ProfileData));
	}

	private void SaveTrustStore()
	{
		lock (_saveLock)
		{
			var peers = TrustStore.GetAll().OrderBy(p => p.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
			WriteAtomically(Path.Combine(_folder, TrustFileName), JsonSerializer.SerializeToUtf8Bytes(peers, LanProfileJsonContext.Default.ListTrustedPeer));
		}
	}

	private static T? TryRead<T>(string path, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo)
		where T : class
	{
		try
		{
			return File.Exists(path) ? JsonSerializer.Deserialize(File.ReadAllBytes(path), typeInfo) : null;
		}
		catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	private static void WriteAtomically(string path, byte[] content)
	{
		var temporaryPath = path + ".tmp";
		File.WriteAllBytes(temporaryPath, content);
		File.Move(temporaryPath, path, true);
	}

	internal sealed class ProfileData
	{
		public Guid Id { get; set; }

		public bool IsEnabled { get; set; }
	}
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(LanProfile.ProfileData))]
[JsonSerializable(typeof(List<TrustedPeer>))]
internal sealed partial class LanProfileJsonContext : JsonSerializerContext
{
}
