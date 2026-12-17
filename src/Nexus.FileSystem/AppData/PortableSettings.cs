// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Files.Storage
{
	/// <summary>
	/// Settings of the portable version, in a JSON file. Several NEXUS processes can share it:
	/// writes are serialized by a named mutex, and reads pick up changes made by the other processes.
	/// Values keep their type (bool, numbers, string, Guid, dates), like the package settings.
	/// </summary>
	public sealed class PortableSettings : IDictionary<string, object>
	{
		private readonly string _path;
		private readonly string _mutexName;
		private readonly Lock _lock = new();
		private Dictionary<string, object> _values = new(StringComparer.Ordinal);
		private DateTime _loadedWriteTime;
		private long _loadedLength = -1;

		public PortableSettings(string path)
		{
			_path = path;
			var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())))[..16];
			_mutexName = $@"Local\NEXUS.PortableSettings.{hash}";
		}

		public object this[string key]
		{
			get => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException(key);
			set => Update(values => values[key] = Check(value));
		}

		public ICollection<string> Keys
			=> Snapshot().Keys;

		public ICollection<object> Values
			=> Snapshot().Values;

		public int Count
			=> Snapshot().Count;

		public bool IsReadOnly
			=> false;

		public void Add(string key, object value)
			=> Update(values => values.Add(key, Check(value)));

		public void Add(KeyValuePair<string, object> item)
			=> Add(item.Key, item.Value);

		public void Clear()
			=> Update(values => values.Clear());

		public bool Contains(KeyValuePair<string, object> item)
			=> TryGetValue(item.Key, out var value) && Equals(value, item.Value);

		public bool ContainsKey(string key)
			=> Snapshot().ContainsKey(key);

		public void CopyTo(KeyValuePair<string, object>[] array, int arrayIndex)
			=> ((ICollection<KeyValuePair<string, object>>)Snapshot()).CopyTo(array, arrayIndex);

		public IEnumerator<KeyValuePair<string, object>> GetEnumerator()
			=> Snapshot().GetEnumerator();

		public bool Remove(string key)
		{
			var removed = false;
			Update(values => removed = values.Remove(key));
			return removed;
		}

		public bool Remove(KeyValuePair<string, object> item)
			=> Contains(item) && Remove(item.Key);

		public bool TryGetValue(string key, [MaybeNullWhen(false)] out object value)
			=> Snapshot().TryGetValue(key, out value);

		IEnumerator IEnumerable.GetEnumerator()
			=> GetEnumerator();

		private Dictionary<string, object> Snapshot()
		{
			lock (_lock)
			{
				ReloadIfChanged();
				return new(_values, StringComparer.Ordinal);
			}
		}

		private void Update(Action<Dictionary<string, object>> change)
		{
			lock (_lock)
			{
				using var mutex = new Mutex(false, _mutexName);
				try
				{
					mutex.WaitOne();
				}
				catch (AbandonedMutexException)
				{
					// Another process ended while writing; the file is written atomically, so it is still whole.
				}

				try
				{
					ReloadIfChanged();
					change(_values);
					Save();
				}
				finally
				{
					mutex.ReleaseMutex();
				}
			}
		}

		private void ReloadIfChanged()
		{
			var info = new FileInfo(_path);
			if (!info.Exists)
			{
				if (_loadedLength != -1)
					_values = new(StringComparer.Ordinal);

				_loadedLength = -1;
				return;
			}

			if (info.LastWriteTimeUtc == _loadedWriteTime && info.Length == _loadedLength)
				return;

			try
			{
				_values = Read(File.ReadAllBytes(_path));
				_loadedWriteTime = info.LastWriteTimeUtc;
				_loadedLength = info.Length;
			}
			catch (IOException)
			{
				// Being replaced by another process: keep the values loaded last.
			}
			catch (JsonException)
			{
				_values = new(StringComparer.Ordinal);
			}
		}

		private void Save()
		{
			Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
			var temp = _path + ".tmp";
			File.WriteAllBytes(temp, Write(_values));
			File.Move(temp, _path, true);
			var info = new FileInfo(_path);
			_loadedWriteTime = info.LastWriteTimeUtc;
			_loadedLength = info.Length;
		}

		private static object Check(object value)
			=> value switch
			{
				bool or string or byte or short or ushort or int or uint or long or ulong or float or double or char or Guid or DateTimeOffset or TimeSpan => value,
				null => throw new ArgumentNullException(nameof(value)),
				_ => throw new ArgumentException($"Type not supported in settings: {value.GetType().Name}", nameof(value)),
			};

		internal static byte[] Write(Dictionary<string, object> values)
		{
			using var stream = new MemoryStream();
			using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
			{
				writer.WriteStartObject();
				foreach (var (key, value) in values.OrderBy(pair => pair.Key, StringComparer.Ordinal))
				{
					writer.WriteStartObject(key);
					var (type, text) = value switch
					{
						bool b => ("bool", b ? "true" : "false"),
						string s => ("string", s),
						byte n => ("byte", n.ToString(CultureInfo.InvariantCulture)),
						short n => ("int16", n.ToString(CultureInfo.InvariantCulture)),
						ushort n => ("uint16", n.ToString(CultureInfo.InvariantCulture)),
						int n => ("int32", n.ToString(CultureInfo.InvariantCulture)),
						uint n => ("uint32", n.ToString(CultureInfo.InvariantCulture)),
						long n => ("int64", n.ToString(CultureInfo.InvariantCulture)),
						ulong n => ("uint64", n.ToString(CultureInfo.InvariantCulture)),
						float n => ("single", n.ToString("R", CultureInfo.InvariantCulture)),
						double n => ("double", n.ToString("R", CultureInfo.InvariantCulture)),
						char c => ("char", c.ToString()),
						Guid g => ("guid", g.ToString("D")),
						DateTimeOffset d => ("datetime", d.ToString("O", CultureInfo.InvariantCulture)),
						TimeSpan t => ("timespan", t.ToString("c", CultureInfo.InvariantCulture)),
						_ => throw new ArgumentException($"Type not supported in settings: {value.GetType().Name}"),
					};
					writer.WriteString("type", type);
					writer.WriteString("value", text);
					writer.WriteEndObject();
				}

				writer.WriteEndObject();
			}

			return stream.ToArray();
		}

		internal static Dictionary<string, object> Read(byte[] json)
		{
			var values = new Dictionary<string, object>(StringComparer.Ordinal);
			using var document = JsonDocument.Parse(json);
			foreach (var property in document.RootElement.EnumerateObject())
			{
				if (property.Value.ValueKind != JsonValueKind.Object ||
					!property.Value.TryGetProperty("type", out var typeElement) ||
					!property.Value.TryGetProperty("value", out var valueElement))
					continue;

				var text = valueElement.GetString() ?? string.Empty;
				var c = CultureInfo.InvariantCulture;
				object? value = typeElement.GetString() switch
				{
					"bool" => text == "true",
					"string" => text,
					"byte" => byte.Parse(text, c),
					"int16" => short.Parse(text, c),
					"uint16" => ushort.Parse(text, c),
					"int32" => int.Parse(text, c),
					"uint32" => uint.Parse(text, c),
					"int64" => long.Parse(text, c),
					"uint64" => ulong.Parse(text, c),
					"single" => float.Parse(text, c),
					"double" => double.Parse(text, c),
					"char" => text.Length == 1 ? text[0] : null,
					"guid" => Guid.Parse(text),
					"datetime" => DateTimeOffset.Parse(text, c),
					"timespan" => TimeSpan.Parse(text, c),
					_ => null,
				};
				if (value is not null)
					values[property.Name] = value;
			}

			return values;
		}
	}
}
