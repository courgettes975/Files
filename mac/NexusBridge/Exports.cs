using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;

namespace Nexus.Mac.Bridge;

/// <summary>
/// C entry points used by the Swift app. Every call takes a method name and JSON
/// arguments, and answers with JSON: {"ok":true,"result":...} or {"ok":false,"error":"..."}.
/// Long jobs run in the background and report through the registered callback.
/// </summary>
public static unsafe class Exports
{
	static delegate* unmanaged<long, byte*, int, void> _callback;
	static long _nextToken;
	internal static readonly ConcurrentDictionary<long, CancellationTokenSource> _jobs = new();

	[UnmanagedCallersOnly(EntryPoint = "nexus_set_callback")]
	public static void SetCallback(delegate* unmanaged<long, byte*, int, void> callback) => _callback = callback;

	[UnmanagedCallersOnly(EntryPoint = "nexus_call")]
	public static byte* Call(byte* method, byte* json)
	{
		var name = Utf8(method);
		var args = ParseArgs(json);
		JsonNode response;
		try
		{
			response = new JsonObject { ["ok"] = true, ["result"] = Dispatcher.Call(name, args) };
		}
		catch (Exception ex)
		{
			response = Error(ex);
		}
		return ToUtf8(response.ToJsonString());
	}

	[UnmanagedCallersOnly(EntryPoint = "nexus_start")]
	public static long Start(byte* method, byte* json)
	{
		var name = Utf8(method);
		var args = ParseArgs(json);
		var token = Interlocked.Increment(ref _nextToken);
		var cts = new CancellationTokenSource();
		_jobs[token] = cts;
		JobRunner.Run(token, name, args, cts);
		return token;
	}

	[UnmanagedCallersOnly(EntryPoint = "nexus_cancel")]
	public static void Cancel(long token)
	{
		if (_jobs.TryGetValue(token, out var cts))
			try { cts.Cancel(); } catch (ObjectDisposedException) { }
	}

	[UnmanagedCallersOnly(EntryPoint = "nexus_free")]
	public static void Free(byte* pointer) => NativeMemory.Free(pointer);

	internal static void Send(long token, JsonNode payload, bool final)
	{
		var callback = _callback;
		if (callback == null)
			return;
		var bytes = ToUtf8(payload.ToJsonString());
		try { callback(token, bytes, final ? 1 : 0); }
		finally { NativeMemory.Free(bytes); }
	}

	internal static JsonObject Error(Exception ex) => new() { ["ok"] = false, ["error"] = ex.Message, ["type"] = ex.GetType().Name };

	static JsonObject ParseArgs(byte* json)
	{
		var text = Utf8(json);
		if (string.IsNullOrWhiteSpace(text))
			return new JsonObject();
		return JsonNode.Parse(text) as JsonObject ?? new JsonObject();
	}

	static string Utf8(byte* text) => text == null ? string.Empty : Marshal.PtrToStringUTF8((nint)text) ?? string.Empty;

	static byte* ToUtf8(string text)
	{
		var count = Encoding.UTF8.GetByteCount(text);
		var buffer = (byte*)NativeMemory.Alloc((nuint)count + 1);
		Encoding.UTF8.GetBytes(text, new Span<byte>(buffer, count));
		buffer[count] = 0;
		return buffer;
	}
}

/// <summary>A running background job: cancellation and progress reports.</summary>
public sealed class Job(long token, CancellationToken cancellation)
{
	public CancellationToken Cancellation { get; } = cancellation;

	public void Progress(JsonNode payload) => Exports.Send(token, payload, false);
}

/// <summary>Runs a background job outside the unsafe context and reports its end.</summary>
static class JobRunner
{
	public static void Run(long token, string name, JsonObject args, CancellationTokenSource cts) => _ = Task.Run(async () =>
	{
		JsonNode final;
		try
		{
			var result = await Dispatcher.StartAsync(name, args, new Job(token, cts.Token));
			final = new JsonObject { ["ok"] = true, ["result"] = result };
		}
		catch (OperationCanceledException)
		{
			final = new JsonObject { ["ok"] = false, ["cancelled"] = true, ["error"] = "cancelled" };
		}
		catch (Exception ex)
		{
			final = Exports.Error(ex);
		}
		Exports._jobs.TryRemove(token, out _);
		cts.Dispose();
		Exports.Send(token, final, true);
	});
}
