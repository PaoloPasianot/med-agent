using System.Net;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using MedAgent.Core.Configuration;
using MedAgent.Core.Diagnostics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MedAgent.Core.Models;

/// <summary>
/// Il modello locale come <see cref="IChatClient"/>: parla il formato OpenAI "chat completions"
/// in streaming con il motore su questo PC (FR-001 … FR-006).
/// </summary>
public sealed class LocalChatClient : IChatClient
{
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(30);

    private readonly HttpClient _http;
    private readonly ModelOptions _options;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;
    private readonly Uri _completionsUri;

    public LocalChatClient(
        ModelOptions options,
        ILogger<LocalChatClient>? logger = null,
        HttpClient? httpClient = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        LoopbackGuard.EnsureLoopback(options);
        _options = options;
        _logger = logger ?? NullLogger<LocalChatClient>.Instance;
        _http = httpClient ?? LoopbackGuard.CreateHttpClient(options.Endpoint);
        _time = timeProvider ?? TimeProvider.System;
        _completionsUri = new Uri(options.Endpoint, "chat/completions");
    }

    /// <summary>Attesa prima del primo nuovo tentativo; raddoppia a ogni tentativo.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(1);

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        await GetStreamingResponseAsync(messages, options, cancellationToken)
            .ToChatResponseAsync(cancellationToken);

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var messageList = messages as IReadOnlyCollection<ChatMessage> ?? [.. messages];
        var body = OpenAIRequestWriter.Write(messageList, options, _options);
        // Gli identificatori già usati nella conversazione: un motore che li ripete (call_0, call_1…)
        // farebbe confondere una chiamata nuova con una vecchia.
        var usedCallIds = messageList.SelectMany(m => m.Contents).OfType<FunctionCallContent>().Select(c => c.CallId)
            .ToHashSet(StringComparer.Ordinal);
        Log.ModelRequest(_logger, options?.ModelId ?? _options.ModelId, messageList.Count, options?.Tools?.Count ?? 0);

        using var response = await SendWithRetryAsync(body, cancellationToken);
        var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var events = SseParser.Create(stream).EnumerateAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);

        var messageId = Guid.NewGuid().ToString("N");
        var filter = new ThinkTagFilter();
        var calls = new SortedDictionary<int, PendingCall>();
        string? responseId = null;
        string? finish = null;

        while (true)
        {
            SseItem<string> item;
            try
            {
                if (!await events.MoveNextAsync())
                {
                    break;
                }

                item = events.Current;
            }
            catch (Exception e) when (e is IOException or HttpRequestException)
            {
                // A metà risposta non si riprova (FR-005).
                throw Fail(new ModelException(ModelErrorKind.Unreachable, innerException: e));
            }

            if (item.Data is "[DONE]")
            {
                break;
            }

            if (item.Data.Length == 0)
            {
                continue;
            }

            using var chunk = ParseChunk(item.Data);
            var root = chunk.RootElement;
            if (root.TryGetProperty("error", out var error))
            {
                throw Fail(ClassifyError(HttpStatusCode.OK, error));
            }

            responseId ??= GetString(root, "id");
            if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
            {
                yield return Update(messageId, responseId, new UsageContent(ReadUsage(usage)));
            }

            if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array
                || choices.GetArrayLength() == 0)
            {
                continue;
            }

            var choice = choices[0];
            finish = GetString(choice, "finish_reason") ?? finish;
            if (!choice.TryGetProperty("delta", out var delta) || delta.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var reasoning = GetString(delta, "reasoning_content") ?? GetString(delta, "reasoning");
            if (!string.IsNullOrEmpty(reasoning))
            {
                yield return Update(messageId, responseId, new TextReasoningContent(reasoning));
            }

            var content = GetString(delta, "content");
            if (!string.IsNullOrEmpty(content))
            {
                foreach (var (text, isReasoning) in filter.Feed(content))
                {
                    yield return Update(messageId, responseId, isReasoning ? new TextReasoningContent(text) : new TextContent(text));
                }
            }

            if (delta.TryGetProperty("tool_calls", out var toolCalls) && toolCalls.ValueKind == JsonValueKind.Array)
            {
                AccumulateToolCalls(toolCalls, calls);
            }
        }

        foreach (var (text, isReasoning) in filter.Flush())
        {
            yield return Update(messageId, responseId, isReasoning ? new TextReasoningContent(text) : new TextContent(text));
        }

        var final = new ChatResponseUpdate
        {
            Role = ChatRole.Assistant,
            MessageId = messageId,
            ResponseId = responseId,
            ModelId = _options.ModelId,
            FinishReason = MapFinishReason(finish, calls.Count > 0),
        };
        foreach (var call in calls.Values)
        {
            final.Contents.Add(call.ToContent(truncated: finish == "length", usedCallIds));
        }

        yield return final;
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (serviceKey is not null)
        {
            return null;
        }

        if (serviceType == typeof(ChatClientMetadata))
        {
            return new ChatClientMetadata("medagent-local", _options.Endpoint, _options.ModelId);
        }

        return serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose() => _http.Dispose();

    private static JsonDocument ParseChunk(string data)
    {
        try
        {
            return JsonDocument.Parse(data);
        }
        catch (JsonException e)
        {
            throw new ModelException(ModelErrorKind.ServerError, "risposta non leggibile", e);
        }
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static UsageDetails ReadUsage(JsonElement usage)
    {
        static long? Number(JsonElement element, string name) =>
            element.TryGetProperty(name, out var value) && value.TryGetInt64(out var number) ? number : null;

        return new UsageDetails
        {
            InputTokenCount = Number(usage, "prompt_tokens"),
            OutputTokenCount = Number(usage, "completion_tokens"),
            TotalTokenCount = Number(usage, "total_tokens"),
        };
    }

    private static void AccumulateToolCalls(JsonElement toolCalls, SortedDictionary<int, PendingCall> calls)
    {
        foreach (var call in toolCalls.EnumerateArray())
        {
            var index = call.TryGetProperty("index", out var i) && i.TryGetInt32(out var n) ? n : calls.Count;
            if (!calls.TryGetValue(index, out var pending))
            {
                calls[index] = pending = new PendingCall();
            }

            pending.Id ??= GetString(call, "id");
            if (call.TryGetProperty("function", out var function) && function.ValueKind == JsonValueKind.Object)
            {
                pending.Name.Append(GetString(function, "name"));
                pending.Arguments.Append(GetString(function, "arguments"));
            }
        }
    }

    private static ChatFinishReason? MapFinishReason(string? finish, bool hasToolCalls) => finish switch
    {
        _ when hasToolCalls => ChatFinishReason.ToolCalls,
        "stop" => ChatFinishReason.Stop,
        "length" => ChatFinishReason.Length,
        "tool_calls" => ChatFinishReason.ToolCalls,
        "content_filter" => ChatFinishReason.ContentFilter,
        null => null,
        _ => new ChatFinishReason(finish),
    };

    private static ModelException ClassifyError(HttpStatusCode status, JsonElement error)
    {
        var message = error.ValueKind == JsonValueKind.Object ? GetString(error, "message") : error.ToString();
        var code = error.ValueKind == JsonValueKind.Object ? GetString(error, "code") : null;
        if (code == "context_length_exceeded" || status == HttpStatusCode.RequestEntityTooLarge || MentionsContext(message))
        {
            return new ModelException(ModelErrorKind.ContextExceeded, message);
        }

        var kind = (int)status is >= 400 and < 500 ? ModelErrorKind.BadRequest : ModelErrorKind.ServerError;
        return new ModelException(kind, message);
    }

    private static bool MentionsContext(string? message) =>
        message is not null
        && (message.Contains("context length", StringComparison.OrdinalIgnoreCase)
            || message.Contains("maximum context", StringComparison.OrdinalIgnoreCase)
            || message.Contains("context window", StringComparison.OrdinalIgnoreCase));

    private ChatResponseUpdate Update(string messageId, string? responseId, AIContent content) => new()
    {
        Role = ChatRole.Assistant,
        MessageId = messageId,
        ResponseId = responseId,
        ModelId = _options.ModelId,
        Contents = [content],
    };

    private ModelException Fail(ModelException exception)
    {
        Log.ModelError(_logger, exception.Kind.ToString());
        return exception;
    }

    /// <summary>Manda la richiesta e aspetta le intestazioni della risposta; riprova solo qui,
    /// prima che sia arrivato un token (FR-005).</summary>
    private async Task<HttpResponseMessage> SendWithRetryAsync(byte[] body, CancellationToken cancellationToken)
    {
        var delay = RetryDelay;
        for (var attempt = 0; ; attempt++)
        {
            ModelException failure;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, _completionsUri)
                {
                    Content = new ByteArrayContent(body) { Headers = { ContentType = new("application/json") } },
                };
                var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    return response;
                }

                failure = await ReadErrorAsync(response, cancellationToken);
                response.Dispose();
            }
            catch (HttpRequestException e)
            {
                failure = new ModelException(ModelErrorKind.Unreachable, innerException: e);
            }

            if (!failure.IsTransient || attempt >= _options.MaxRetries)
            {
                throw Fail(failure);
            }

            Log.ModelRetry(_logger, attempt + 1, _options.MaxRetries, failure.Kind.ToString());
            await Task.Delay(delay, _time, cancellationToken);
            delay = delay * 2 < MaxRetryDelay ? delay * 2 : MaxRetryDelay;
        }
    }

    private static async Task<ModelException> ReadErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        try
        {
            using var document = JsonDocument.Parse(text);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("error", out var error))
            {
                return ClassifyError(response.StatusCode, error);
            }
        }
        catch (JsonException)
        {
            // Non è JSON: vale lo stato HTTP.
        }

        var kind = response.StatusCode == HttpStatusCode.RequestEntityTooLarge ? ModelErrorKind.ContextExceeded
            : (int)response.StatusCode is >= 400 and < 500 ? ModelErrorKind.BadRequest
            : ModelErrorKind.ServerError;
        return new ModelException(kind, text.Length > 300 ? text[..300] : text);
    }

    private sealed class PendingCall
    {
        public string? Id { get; set; }

        public StringBuilder Name { get; } = new();

        public StringBuilder Arguments { get; } = new();

        public FunctionCallContent ToContent(bool truncated, HashSet<string> usedCallIds)
        {
            var name = ToolArgumentRepair.NormalizeName(Name.ToString());
            var id = Id;
            if (string.IsNullOrEmpty(id) || !usedCallIds.Add(id))
            {
                id = "call_" + Guid.NewGuid().ToString("N")[..24];
                usedCallIds.Add(id);
            }

            var arguments = ToolArgumentRepair.Parse(Arguments.ToString(), out var error);
            if (truncated && arguments is null)
            {
                error = "La chiamata allo strumento è stata troncata dal limite di token. Riprova con argomenti più corti.";
            }

            return new FunctionCallContent(id, name, arguments ?? new Dictionary<string, object?>())
            {
                // FunctionInvokingChatClient riporta al modello l'eccezione invece di eseguire lo strumento.
                Exception = error is null ? null : new ArgumentException(error),
            };
        }
    }
}
