// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nexus.Cloud.Remote;

/// <summary>
/// Saved connections, in "connections.json" (without passwords). Writes are atomic.
/// </summary>
public sealed class RemoteConnectionStore
{
	private readonly string _filePath;
	private readonly Lock _lock = new();
	private List<RemoteConnection> _connections;

	public RemoteConnectionStore(string folder)
	{
		Directory.CreateDirectory(folder);
		_filePath = Path.Combine(folder, "connections.json");
		_connections = Load(_filePath);
	}

	public IReadOnlyList<RemoteConnection> Connections
	{
		get
		{
			lock (_lock)
				return _connections.OrderBy(connection => connection.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
		}
	}

	/// <summary>Adds the connection, or replaces the one with the same id.</summary>
	public void Save(RemoteConnection connection)
	{
		lock (_lock)
		{
			_connections = [.. _connections.Where(existing => existing.Id != connection.Id), connection];
			Write();
		}
	}

	public void Remove(string id)
	{
		lock (_lock)
		{
			_connections = [.. _connections.Where(existing => existing.Id != id)];
			Write();
		}
	}

	private void Write()
	{
		var temporary = _filePath + ".tmp";
		File.WriteAllText(temporary, JsonSerializer.Serialize(_connections, RemoteJsonContext.Default.ListRemoteConnection));
		File.Move(temporary, _filePath, overwrite: true);
	}

	private static List<RemoteConnection> Load(string filePath)
	{
		try
		{
			return File.Exists(filePath)
				? JsonSerializer.Deserialize(File.ReadAllText(filePath), RemoteJsonContext.Default.ListRemoteConnection) ?? []
				: [];
		}
		catch (JsonException)
		{
			return [];
		}
	}
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(List<RemoteConnection>))]
internal sealed partial class RemoteJsonContext : JsonSerializerContext
{
}
