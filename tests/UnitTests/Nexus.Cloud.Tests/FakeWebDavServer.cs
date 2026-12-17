// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Nexus.Cloud.Tests;

/// <summary>
/// Minimal WebDAV server over a temporary folder, with Basic authentication, for the client tests.
/// </summary>
internal sealed class FakeWebDavServer : IDisposable
{
	public const string UserName = "richard";
	public const string Password = "secret";

	private readonly HttpListener _listener = new();
	private readonly CancellationTokenSource _stop = new();
	private readonly Task _loop;

	public FakeWebDavServer()
	{
		Root = Path.Combine(Path.GetTempPath(), "nexus-dav-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Root);

		var listener = new TcpListener(IPAddress.Loopback, 0);
		listener.Start();
		Port = ((IPEndPoint)listener.LocalEndpoint).Port;
		listener.Stop();

		_listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
		_listener.AuthenticationSchemes = AuthenticationSchemes.Basic;
		_listener.Start();
		_loop = Task.Run(LoopAsync);
	}

	public string Root { get; }

	public int Port { get; }

	public RemoteConnection Connection(string startPath = "/dav")
		=> new() { Protocol = RemoteProtocol.WebDav, Host = "127.0.0.1", Port = Port, UserName = UserName, StartPath = startPath };

	public void Dispose()
	{
		_stop.Cancel();
		_listener.Close();
		try
		{
			_loop.Wait(TimeSpan.FromSeconds(5));
		}
		catch (AggregateException)
		{
		}

		Directory.Delete(Root, recursive: true);
	}

	private async Task LoopAsync()
	{
		while (!_stop.IsCancellationRequested)
		{
			HttpListenerContext context;
			try
			{
				context = await _listener.GetContextAsync();
			}
			catch (Exception)
			{
				return;
			}

			try
			{
				await HandleAsync(context);
			}
			catch (Exception)
			{
				context.Response.StatusCode = 500;
			}
			finally
			{
				context.Response.Close();
			}
		}
	}

	private async Task HandleAsync(HttpListenerContext context)
	{
		var request = context.Request;
		var response = context.Response;
		if (context.User?.Identity is not HttpListenerBasicIdentity identity || identity.Name != UserName || identity.Password != Password)
		{
			response.StatusCode = 401;
			response.AddHeader("WWW-Authenticate", "Basic realm=\"dav\"");
			return;
		}

		// Everything is served under /dav.
		var urlPath = Uri.UnescapeDataString(request.Url!.AbsolutePath).TrimEnd('/');
		if (!urlPath.StartsWith("/dav", StringComparison.Ordinal))
		{
			response.StatusCode = 404;
			return;
		}

		var local = ToLocal(urlPath);
		switch (request.HttpMethod)
		{
			case "PROPFIND":
				if (!File.Exists(local) && !Directory.Exists(local))
				{
					response.StatusCode = 404;
					return;
				}

				var builder = new StringBuilder("<?xml version=\"1.0\"?><D:multistatus xmlns:D=\"DAV:\">");
				Append(builder, urlPath, local);
				if (request.Headers["Depth"] == "1" && Directory.Exists(local))
				{
					foreach (var child in Directory.EnumerateFileSystemEntries(local))
						Append(builder, urlPath + "/" + Path.GetFileName(child), child);
				}

				builder.Append("</D:multistatus>");
				response.StatusCode = 207;
				var bytes = Encoding.UTF8.GetBytes(builder.ToString());
				await response.OutputStream.WriteAsync(bytes);
				return;

			case "GET":
				if (!File.Exists(local))
				{
					response.StatusCode = 404;
					return;
				}

				await using (var file = File.OpenRead(local))
					await file.CopyToAsync(response.OutputStream);
				return;

			case "PUT":
				await using (var file = File.Create(local))
					await request.InputStream.CopyToAsync(file);
				response.StatusCode = 201;
				return;

			case "MKCOL":
				Directory.CreateDirectory(local);
				response.StatusCode = 201;
				return;

			case "DELETE":
				if (Directory.Exists(local))
					Directory.Delete(local, recursive: true);
				else
					File.Delete(local);
				response.StatusCode = 204;
				return;

			case "MOVE":
				var destination = ToLocal(Uri.UnescapeDataString(new Uri(request.Headers["Destination"]!).AbsolutePath).TrimEnd('/'));
				if (Directory.Exists(local))
					Directory.Move(local, destination);
				else
					File.Move(local, destination);
				response.StatusCode = 201;
				return;

			default:
				response.StatusCode = 405;
				return;
		}
	}

	private string ToLocal(string urlPath)
		=> Path.Combine(Root, urlPath["/dav".Length..].TrimStart('/'));

	private static void Append(StringBuilder builder, string urlPath, string local)
	{
		var isDirectory = Directory.Exists(local);
		var href = string.Join('/', urlPath.Split('/').Select(Uri.EscapeDataString)) + (isDirectory ? "/" : string.Empty);
		builder.Append("<D:response><D:href>").Append(href).Append("</D:href><D:propstat><D:prop>");
		builder.Append(isDirectory ? "<D:resourcetype><D:collection/></D:resourcetype>" : "<D:resourcetype/>");
		if (!isDirectory)
			builder.Append("<D:getcontentlength>").Append(new FileInfo(local).Length.ToString(CultureInfo.InvariantCulture)).Append("</D:getcontentlength>");
		builder.Append("<D:getlastmodified>").Append(File.GetLastWriteTimeUtc(local).ToString("R", CultureInfo.InvariantCulture)).Append("</D:getlastmodified>");
		builder.Append("</D:prop><D:status>HTTP/1.1 200 OK</D:status></D:propstat></D:response>");
	}
}
