using System.Collections.Concurrent;
using System.Text.Json.Nodes;

namespace Nexus.Mac.Bridge;

/// <summary>
/// Events pushed to the app (peers, chat, requests...) through one long "events" job,
/// and questions the app answers with "answer".
/// </summary>
static class Events
{
	static Job? _job;
	static readonly TaskCompletionSource _stopped = new();
	static readonly ConcurrentDictionary<string, TaskCompletionSource<string?>> _questions = new();

	public static async Task<JsonNode?> ListenAsync(Job job)
	{
		_job = job;
		using var registration = job.Cancellation.Register(() => _stopped.TrySetResult());
		await _stopped.Task;
		return null;
	}

	public static void Emit(string type, JsonObject payload)
	{
		payload["event"] = type;
		_job?.Progress(payload);
	}

	/// <summary>Asks the app a question and waits for its answer (null when refused or timed out).</summary>
	public static async Task<string?> AskAsync(string type, JsonObject payload, TimeSpan timeout, CancellationToken cancellationToken)
	{
		var id = Guid.NewGuid().ToString("N");
		var answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
		_questions[id] = answer;
		payload["question"] = id;
		Emit(type, payload);
		try
		{
			using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			timer.CancelAfter(timeout);
			using var _ = timer.Token.Register(() => answer.TrySetResult(null));
			return await answer.Task;
		}
		finally
		{
			_questions.TryRemove(id, out _);
		}
	}

	public static JsonNode? Answer(JsonObject args)
	{
		if (_questions.TryGetValue(args.Required("question"), out var answer))
			answer.TrySetResult(args["answer"] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null);
		return null;
	}
}
