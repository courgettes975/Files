// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using Nexus.Network.Transfer;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Files.App.Services.Network
{
	public sealed partial class LanNetworkService
	{
		private const string ReceiveClipboardSetting = "NEXUS.Lan.ReceiveClipboard";
		private const string AutoShareClipboardSetting = "NEXUS.Lan.AutoShareClipboard";

		private bool _clipboardWatched;
		private bool _ignoreClipboardChange;
		private CancellationTokenSource? _clipboardDebounce;

		/// <summary>Whether paired computers may replace the clipboard of this computer.</summary>
		public bool ReceiveClipboard
		{
			get => AppStorage.LocalSettings[ReceiveClipboardSetting] is not false;
			set
			{
				AppStorage.LocalSettings[ReceiveClipboardSetting] = value;
				if (_node is { } node)
				{
					node.ClipboardReceived -= Node_ClipboardReceived;
					if (value)
						node.ClipboardReceived += Node_ClipboardReceived;
				}

				OnPropertyChanged();
			}
		}

		/// <summary>Whether text and images copied on this computer go to every paired computer online.</summary>
		public bool AutoShareClipboard
		{
			get => AppStorage.LocalSettings[AutoShareClipboardSetting] is true;
			set
			{
				AppStorage.LocalSettings[AutoShareClipboardSetting] = value;
				ApplyAutoShareClipboard();
				OnPropertyChanged();
			}
		}

		/// <summary>
		/// Sends the clipboard of this computer to a peer: text and images go to its clipboard, files are sent as a transfer.
		/// Must be called on the UI thread. Returns the text to show to the user.
		/// </summary>
		public async Task<string> SendClipboardAsync(LanPeerItem peer, CancellationToken cancellationToken)
		{
			if (_node is null || peer.ToPeerInfo() is not { } info)
				throw new InvalidOperationException(Strings.LanPeerOffline.GetLocalizedResource());

			var view = Clipboard.GetContent();
			if (view.Contains(StandardDataFormats.StorageItems))
			{
				var items = await view.GetStorageItemsAsync();
				var paths = items.Select(i => i.Path).Where(p => !string.IsNullOrEmpty(p)).ToList();
				if (paths.Count > 0)
				{
					var result = await SendFilesAsync(peer, paths, null, cancellationToken);
					return result.Status == TransferStatus.Completed
						? string.Format(Strings.LanFilesSent.GetLocalizedResource(), result.Files.Count)
						: result.Error ?? Strings.LanTransferRejected.GetLocalizedResource();
				}
			}

			var content = await ReadClipboardAsync(view);
			if (content is null)
				return Strings.LanClipboardEmpty.GetLocalizedResource();

			await _node.SendClipboardAsync(info, content, cancellationToken);
			peer.Messages.Add(new(Environment.UserName, Describe(content), DateTimeOffset.Now, true));
			return Strings.LanClipboardSent.GetLocalizedResource();
		}

		/// <summary>Watches the clipboard when automatic sharing is on. UI thread only.</summary>
		private void ApplyAutoShareClipboard()
		{
			var watch = AutoShareClipboard && _node is not null;
			if (watch == _clipboardWatched)
				return;

			_clipboardWatched = watch;
			if (watch)
				Clipboard.ContentChanged += Clipboard_ContentChanged;
			else
				Clipboard.ContentChanged -= Clipboard_ContentChanged;
		}

		private async void Clipboard_ContentChanged(object? sender, object e)
		{
			// Content set from a peer must not go back out
			if (_ignoreClipboardChange)
			{
				_ignoreClipboardChange = false;
				return;
			}

			_clipboardDebounce?.Cancel();
			var cts = new CancellationTokenSource();
			_clipboardDebounce = cts;
			try
			{
				// Copying often changes the clipboard several times in a row
				await Task.Delay(400, cts.Token);
				if (_node is not { } node)
					return;

				var view = Clipboard.GetContent();
				if (view.Contains(StandardDataFormats.StorageItems) || IsPrivate(view))
					return;

				var content = await ReadClipboardAsync(view);
				if (content is null)
					return;

				var peers = _onlinePeers.Values.Where(p => Peers.Any(i => i.Id == p.Id && i.IsPaired)).ToList();
				foreach (var peer in peers)
				{
					try
					{
						await node.SendClipboardAsync(peer, content, cts.Token);
					}
					catch (Exception ex) when (ex is not OperationCanceledException || !cts.IsCancellationRequested)
					{
						// One unreachable or misbehaving peer must not stop the others
						App.Logger.LogInformation(ex, "Clipboard not shared with {Peer}", peer.DisplayName);
					}
				}
			}
			catch (OperationCanceledException)
			{
			}
			catch (Exception ex)
			{
				// Another application holds the clipboard, or its image cannot be decoded
				App.Logger.LogInformation(ex, "Clipboard could not be read");
			}
		}

		/// <summary>
		/// True when the copying app asked that the content stay out of clipboard history and monitors,
		/// as password managers do: it must not leave this computer either.
		/// </summary>
		private static bool IsPrivate(DataPackageView view)
			=> view.AvailableFormats.Any(format =>
				string.Equals(format, "ExcludeClipboardContentFromMonitorProcessing", StringComparison.OrdinalIgnoreCase) ||
				string.Equals(format, "Clipboard Viewer Ignore", StringComparison.OrdinalIgnoreCase));

		private void Node_ClipboardReceived(object? sender, ClipboardMessage message)
		{
			Dispatcher.TryEnqueue(async () =>
			{
				try
				{
					var package = new DataPackage();
					if (!string.IsNullOrEmpty(message.Content.Text))
						package.SetText(message.Content.Text);

					if (message.Content.ImagePng is { Length: > 0 } image)
					{
						var stream = new InMemoryRandomAccessStream();
						await stream.WriteAsync(image.AsBuffer());
						stream.Seek(0);
						package.SetBitmap(RandomAccessStreamReference.CreateFromStream(stream));
					}

					_ignoreClipboardChange = _clipboardWatched;
					Clipboard.SetContent(package);
					Clipboard.Flush();

					var item = GetOrAddPeer(message.SenderId, message.SenderName, message.SenderMachine);
					item.Address ??= message.SenderAddress;
					item.Messages.Add(new(message.SenderName, Describe(message.Content), message.ReceivedAt, false));
				}
				catch (Exception ex) when (ex is COMException or UnauthorizedAccessException)
				{
					_ignoreClipboardChange = false;
					App.Logger.LogWarning(ex, "Received clipboard could not be set");
					return;
				}

				ShowToast(string.Format(Strings.LanClipboardReceivedTitle.GetLocalizedResource(), message.SenderName, message.SenderMachine), Describe(message.Content));
			});
		}

		/// <summary>Reads text and an image from the clipboard; null if it holds neither.</summary>
		private static async Task<ClipboardContent?> ReadClipboardAsync(DataPackageView view)
		{
			string? text = null;
			if (view.Contains(StandardDataFormats.Text))
			{
				text = await view.GetTextAsync();
				if (text.Length > LanNode.MaxClipboardText)
					text = text[..LanNode.MaxClipboardText];
			}

			byte[]? image = null;
			if (view.Contains(StandardDataFormats.Bitmap))
			{
				var reference = await view.GetBitmapAsync();
				using var source = await reference.OpenReadAsync();
				var decoder = await BitmapDecoder.CreateAsync(source);
				var pixels = await decoder.GetPixelDataAsync(
					BitmapPixelFormat.Bgra8,
					BitmapAlphaMode.Premultiplied,
					new BitmapTransform(),
					ExifOrientationMode.RespectExifOrientation,
					ColorManagementMode.DoNotColorManage);

				using var output = new InMemoryRandomAccessStream();
				var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
				encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, decoder.OrientedPixelWidth, decoder.OrientedPixelHeight, decoder.DpiX, decoder.DpiY, pixels.DetachPixelData());
				await encoder.FlushAsync();

				using var memory = new MemoryStream();
				await output.AsStreamForRead().CopyToAsync(memory);
				if (memory.Length <= LanNode.MaxClipboardImage)
					image = memory.ToArray();
			}

			var content = new ClipboardContent(text, image);
			return content.IsEmpty ? null : content;
		}

		private static string Describe(ClipboardContent content)
		{
			if (content.ImagePng is { Length: > 0 } image)
				return string.Format(Strings.LanClipboardImage.GetLocalizedResource(), ((long)image.Length).ToSizeString());

			var text = content.Text ?? string.Empty;
			return text.Length <= 200 ? text : text[..200] + "...";
		}
	}
}
