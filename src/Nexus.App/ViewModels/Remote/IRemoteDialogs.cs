// Copyright (c) NEXUS
// Licensed under the MIT License.

using Nexus.Cloud.Remote;

namespace Files.App.ViewModels.Remote
{
	/// <summary>
	/// Dialogs shown by the remote connections window.
	/// </summary>
	public interface IRemoteDialogs
	{
		Task<bool> ConfirmTrustAsync(RemoteTrustRequest request);

		Task<bool> ConfirmDeleteAsync(string message);

		/// <returns>The name typed, or null when cancelled.</returns>
		Task<string?> AskNameAsync(string title, string initialName);

		/// <returns>The chosen path, or null when cancelled.</returns>
		string? PickPath(bool folder);
	}
}
