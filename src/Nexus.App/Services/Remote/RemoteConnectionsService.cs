// Copyright (c) NEXUS
// Licensed under the MIT License.

using Nexus.Cloud.Remote;
using System.Collections.ObjectModel;
using System.IO;
using Windows.Security.Credentials;
using Windows.Storage;

namespace Files.App.Services.Remote
{
	/// <summary>
	/// Saved FTP, SFTP and WebDAV connections. Passwords are kept in the Windows credential store, not on disk.
	/// </summary>
	public sealed class RemoteConnectionsService
	{
		private const string VaultResource = "NEXUS.RemoteConnection";

		private readonly RemoteConnectionStore _store;
		private readonly PasswordVault _vault = new();

		public RemoteConnectionsService()
		{
			_store = new RemoteConnectionStore(Path.Combine(ApplicationData.Current.LocalFolder.Path, "Remote"));
			Connections = new(_store.Connections);
		}

		/// <summary>Default folder for downloads.</summary>
		public static string DownloadFolder
			=> Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "NEXUS");

		/// <summary>Changed on the UI thread only.</summary>
		public ObservableCollection<RemoteConnection> Connections { get; }

		public void Save(RemoteConnection connection, string? password)
		{
			_store.Save(connection);
			if (password is not null)
				SetPassword(connection.Id, password);

			Reload();
		}

		public void Delete(RemoteConnection connection)
		{
			_store.Remove(connection.Id);
			RemovePassword(connection.Id);
			Reload();
		}

		public string? GetPassword(string id)
		{
			try
			{
				var credential = _vault.Retrieve(VaultResource, id);
				credential.RetrievePassword();
				return credential.Password;
			}
			catch (Exception)
			{
				// Not saved.
				return null;
			}
		}

		/// <summary>
		/// Connects on a background thread. <paramref name="trustPrompt"/> may block it until the user answers.
		/// A server key accepted by the user is saved with the connection.
		/// </summary>
		public async Task<IRemoteFileSystem> ConnectAsync(RemoteConnection connection, RemoteTrustPrompt trustPrompt, CancellationToken cancellationToken)
		{
			var password = GetPassword(connection.Id);
			var fileSystem = RemoteFileSystemFactory.Create(connection, password, trustPrompt);
			try
			{
				await Task.Run(() => fileSystem.ConnectAsync(cancellationToken), cancellationToken);
			}
			catch
			{
				await fileSystem.DisposeAsync();
				throw;
			}

			if (fileSystem.NewTrustedFingerprint is { } fingerprint)
				Save(connection with { TrustedFingerprint = fingerprint }, null);

			return fileSystem;
		}

		private void SetPassword(string id, string password)
		{
			RemovePassword(id);
			if (!string.IsNullOrEmpty(password))
				_vault.Add(new PasswordCredential(VaultResource, id, password));
		}

		private void RemovePassword(string id)
		{
			try
			{
				_vault.Remove(_vault.Retrieve(VaultResource, id));
			}
			catch (Exception)
			{
				// Not saved.
			}
		}

		private void Reload()
		{
			Connections.Clear();
			foreach (var connection in _store.Connections)
				Connections.Add(connection);
		}
	}
}
