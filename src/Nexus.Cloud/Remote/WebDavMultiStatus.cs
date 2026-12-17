// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Nexus.Cloud.Remote;

/// <summary>
/// Reads the answer of a WebDAV PROPFIND request (RFC 4918 multistatus).
/// </summary>
public static class WebDavMultiStatus
{
	private static readonly XNamespace Dav = "DAV:";

	/// <param name="requestUri">Address the request was sent to, used to resolve relative hrefs.</param>
	/// <returns>One entry per resource, with <see cref="RemoteEntry.Path"/> as the decoded URL path.</returns>
	public static List<RemoteEntry> Parse(Stream xml, Uri requestUri)
	{
		var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
		using var reader = XmlReader.Create(xml, settings);
		var document = XDocument.Load(reader);

		var entries = new List<RemoteEntry>();
		foreach (var response in document.Descendants(Dav + "response"))
		{
			var href = response.Element(Dav + "href")?.Value.Trim();
			if (string.IsNullOrEmpty(href) || !Uri.TryCreate(requestUri, href, out var uri))
				continue;

			var path = RemotePath.Normalize(Uri.UnescapeDataString(uri.AbsolutePath));
			var properties = response
				.Elements(Dav + "propstat")
				.Where(propstat => IsSuccess(propstat.Element(Dav + "status")?.Value))
				.Select(propstat => propstat.Element(Dav + "prop"))
				.OfType<XElement>()
				.ToList();

			var isDirectory = properties.Any(prop => prop.Element(Dav + "resourcetype")?.Element(Dav + "collection") is not null);
			var lengthText = properties.Select(prop => prop.Element(Dav + "getcontentlength")?.Value).FirstOrDefault(value => value is not null);
			var modifiedText = properties.Select(prop => prop.Element(Dav + "getlastmodified")?.Value).FirstOrDefault(value => value is not null);

			entries.Add(new RemoteEntry(
				RemotePath.GetName(path),
				path,
				isDirectory,
				!isDirectory && long.TryParse(lengthText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var length) ? length : -1,
				DateTimeOffset.TryParse(modifiedText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var modified) ? modified : null));
		}

		return entries;
	}

	private static bool IsSuccess(string? status)
		=> status is null || status.Contains(" 200 ", StringComparison.Ordinal) || status.EndsWith(" 200", StringComparison.Ordinal);
}
