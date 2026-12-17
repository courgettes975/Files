// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Text;

namespace Nexus.Cloud.Remote;

/// <summary>
/// WebDAV over HTTP or HTTPS (RFC 4918), with Basic or Digest authentication.
/// </summary>
public sealed class WebDavRemoteFileSystem : IRemoteFileSystem
{
	private const string PropFindBody =
		"""<?xml version="1.0" encoding="utf-8"?><d:propfind xmlns:d="DAV:"><d:prop><d:resourcetype/><d:getcontentlength/><d:getlastmodified/></d:prop></d:propfind>""";

	private static readonly HttpMethod PropFind = new("PROPFIND");
	private static readonly HttpMethod MkCol = new("MKCOL");
	private static readonly HttpMethod Move = new("MOVE");

	private readonly HttpClient _http;
	private readonly RemoteTrustGate _trust;
	private readonly Uri _baseUri;

	public WebDavRemoteFileSystem(RemoteConnection connection, string? password, RemoteTrustPrompt? trustPrompt)
	{
		Connection = connection;
		_trust = new RemoteTrustGate(connection, trustPrompt);

		var scheme = connection.Protocol == RemoteProtocol.WebDav ? Uri.UriSchemeHttp : Uri.UriSchemeHttps;
		_baseUri = new UriBuilder(scheme, connection.Host, connection.EffectivePort).Uri;

		var handler = new SocketsHttpHandler
		{
			PreAuthenticate = true,
			AllowAutoRedirect = false,
			ConnectTimeout = TimeSpan.FromSeconds(20),
		};

		if (!string.IsNullOrEmpty(connection.UserName))
			handler.Credentials = new NetworkCredential(connection.UserName, password ?? string.Empty);

		handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, errors)
			=> certificate is not null && _trust.Check(RemoteTrustGate.CertificateFingerprint(certificate), errors == SslPolicyErrors.None);

		_http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
	}

	public RemoteConnection Connection { get; }

	public string? NewTrustedFingerprint
		=> _trust.NewTrustedFingerprint;

	public async Task ConnectAsync(CancellationToken cancellationToken = default)
	{
		using var response = await SendPropFindAsync(Connection.StartPath, "0", cancellationToken).ConfigureAwait(false);
		await EnsureSuccessAsync(response, Connection.StartPath).ConfigureAwait(false);
	}

	public async Task<IReadOnlyList<RemoteEntry>> ListAsync(string path, CancellationToken cancellationToken = default)
	{
		var folder = RemotePath.Normalize(path);
		using var response = await SendPropFindAsync(folder, "1", cancellationToken).ConfigureAwait(false);
		await EnsureSuccessAsync(response, folder).ConfigureAwait(false);

		await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
		var entries = WebDavMultiStatus.Parse(stream, ToUri(folder, isDirectory: true));
		return RemoteStreams.Sort(entries.Where(entry => entry.Path != folder));
	}

	public async Task DownloadAsync(string remotePath, Stream destination, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
	{
		using var request = new HttpRequestMessage(HttpMethod.Get, ToUri(remotePath, isDirectory: false));
		using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
		await EnsureSuccessAsync(response, remotePath).ConfigureAwait(false);

		await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
		await RemoteStreams.CopyAsync(source, destination, progress, cancellationToken).ConfigureAwait(false);
	}

	public async Task UploadAsync(Stream source, string remotePath, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
	{
		using var request = new HttpRequestMessage(HttpMethod.Put, ToUri(remotePath, isDirectory: false))
		{
			Content = new ProgressContent(source, progress),
		};
		request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

		using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
		await EnsureSuccessAsync(response, remotePath).ConfigureAwait(false);
	}

	public async Task CreateDirectoryAsync(string path, CancellationToken cancellationToken = default)
	{
		using var request = new HttpRequestMessage(MkCol, ToUri(path, isDirectory: true));
		using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
		await EnsureSuccessAsync(response, path).ConfigureAwait(false);
	}

	public async Task DeleteAsync(RemoteEntry entry, CancellationToken cancellationToken = default)
	{
		using var request = new HttpRequestMessage(HttpMethod.Delete, ToUri(entry.Path, entry.IsDirectory));
		using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
		await EnsureSuccessAsync(response, entry.Path).ConfigureAwait(false);
	}

	public async Task RenameAsync(string path, string newPath, CancellationToken cancellationToken = default)
	{
		using var request = new HttpRequestMessage(Move, ToUri(path, isDirectory: false));
		request.Headers.Add("Destination", ToUri(newPath, isDirectory: false).AbsoluteUri);
		request.Headers.Add("Overwrite", "F");
		using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
		await EnsureSuccessAsync(response, path).ConfigureAwait(false);
	}

	public ValueTask DisposeAsync()
	{
		_http.Dispose();
		return ValueTask.CompletedTask;
	}

	internal Uri ToUri(string path, bool isDirectory)
	{
		var normalized = RemotePath.Normalize(path);
		var escaped = string.Join('/', normalized.Split('/').Select(Uri.EscapeDataString));
		if (isDirectory && !escaped.EndsWith('/'))
			escaped += "/";

		return new Uri(_baseUri, escaped);
	}

	private async Task<HttpResponseMessage> SendPropFindAsync(string path, string depth, CancellationToken cancellationToken)
	{
		using var request = new HttpRequestMessage(PropFind, ToUri(path, isDirectory: true))
		{
			Content = new StringContent(PropFindBody, Encoding.UTF8, "application/xml"),
		};
		request.Headers.Add("Depth", depth);
		return await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
	}

	private static Task EnsureSuccessAsync(HttpResponseMessage response, string path)
	{
		if (response.IsSuccessStatusCode)
			return Task.CompletedTask;

		if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
			throw new UnauthorizedAccessException($"{(int)response.StatusCode} {response.ReasonPhrase}: {path}");

		throw new IOException($"{(int)response.StatusCode} {response.ReasonPhrase}: {path}");
	}

	private sealed class ProgressContent(Stream source, IProgress<long>? progress) : HttpContent
	{
		protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
			=> RemoteStreams.CopyAsync(source, stream, progress, CancellationToken.None);

		protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
			=> RemoteStreams.CopyAsync(source, stream, progress, cancellationToken);

		protected override bool TryComputeLength(out long length)
		{
			if (source.CanSeek)
			{
				length = source.Length - source.Position;
				return true;
			}

			length = 0;
			return false;
		}
	}
}
