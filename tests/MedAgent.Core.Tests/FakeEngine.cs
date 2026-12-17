using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace MedAgent.Core.Tests;

/// <summary>
/// Un motore finto: un server HTTP su 127.0.0.1 che risponde nel formato del motore vero
/// (colibri-gemma, <c>c/openai_server.py</c>) con le risposte messe in coda dalla prova.
/// </summary>
internal sealed class FakeEngine : IAsyncDisposable
{
    private readonly HttpListener _listener = new();
    private readonly ConcurrentQueue<Func<HttpListenerContext, Task>> _replies = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;

    public FakeEngine()
    {
        Port = FreePort();
        _listener.Prefixes.Add(string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{Port}/"));
        _listener.Start();
        _loop = Task.Run(ServeAsync);
    }

    public int Port { get; }

    /// <summary>I corpi delle richieste a <c>/v1/chat/completions</c>, in ordine di arrivo.</summary>
    public List<JsonElement> Requests { get; } = [];

    public int RepliesLeft => _replies.Count;

    public static int FreePort()
    {
        using var socket = new TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        return ((IPEndPoint)socket.LocalEndpoint).Port;
    }

    /// <summary>Una risposta di testo, con eventuale ragionamento prima.</summary>
    public FakeEngine ReplyText(string text, string? reasoning = null, string finish = "stop", int promptTokens = 100, int completionTokens = 20)
    {
        var chunks = new List<string>();
        if (reasoning is not null)
        {
            chunks.Add(Delta(new { reasoning_content = reasoning }));
        }

        // In due pezzi, come arriva dal motore.
        var half = text.Length / 2;
        if (text.Length > 0)
        {
            chunks.Add(Delta(new { content = text[..half] }));
            chunks.Add(Delta(new { content = text[half..] }));
        }

        return ReplyChunks(chunks, finish, promptTokens, completionTokens);
    }

    /// <summary>Una chiamata a uno strumento: un solo blocco alla fine, come fa il motore.</summary>
    public FakeEngine ReplyToolCall(string name, string arguments, string? reasoning = null, string? id = null)
    {
        var chunks = new List<string>();
        if (reasoning is not null)
        {
            chunks.Add(Delta(new { reasoning_content = reasoning }));
        }

        chunks.Add(Delta(new
        {
            tool_calls = new[] { new { index = 0, id = id ?? "call_" + Guid.NewGuid().ToString("N")[..8], type = "function", function = new { name, arguments } } },
        }));
        return ReplyChunks(chunks, "tool_calls", 100, 20);
    }

    public FakeEngine ReplyChunks(IEnumerable<string> chunks, string finish = "stop", int promptTokens = 100, int completionTokens = 20)
    {
        var lines = chunks.ToList();
        lines.Add("{\"id\":\"chatcmpl-1\",\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":\"" + finish + "\"}]}");
        lines.Add(JsonSerializer.Serialize(new
        {
            id = "chatcmpl-1",
            choices = Array.Empty<object>(),
            usage = new { prompt_tokens = promptTokens, completion_tokens = completionTokens, total_tokens = promptTokens + completionTokens },
        }));
        lines.Add("[DONE]");
        _replies.Enqueue(context => WriteEventsAsync(context, lines));
        return this;
    }

    /// <summary>Una risposta d'errore HTTP nel formato del motore.</summary>
    public FakeEngine ReplyError(int status, string message, string? code = null)
    {
        _replies.Enqueue(async context =>
        {
            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json";
            var body = JsonSerializer.SerializeToUtf8Bytes(new { error = new { message, type = "invalid_request_error", param = (string?)null, code } });
            await context.Response.OutputStream.WriteAsync(body);
            context.Response.Close();
        });
        return this;
    }

    /// <summary>Scrive l'inizio di una risposta e poi resta in silenzio finché il client non chiude: per provare lo Stop.</summary>
    public FakeEngine ReplyHanging(string firstText)
    {
        _replies.Enqueue(async context =>
        {
            context.Response.ContentType = "text/event-stream";
            var first = Encoding.UTF8.GetBytes("data: " + Delta(new { content = firstText }) + "\n\n");
            await context.Response.OutputStream.WriteAsync(first);
            await context.Response.OutputStream.FlushAsync();
            try
            {
                while (!_stop.IsCancellationRequested)
                {
                    await Task.Delay(50, _stop.Token);
                    await context.Response.OutputStream.WriteAsync(": keepalive\n\n"u8.ToArray());
                    await context.Response.OutputStream.FlushAsync();
                }
            }
            catch (Exception e) when (e is HttpListenerException or IOException or OperationCanceledException or ObjectDisposedException)
            {
                // Il client ha chiuso: è quello che la prova aspetta.
            }
        });
        return this;
    }

    public static string Delta(object delta) =>
        JsonSerializer.Serialize(new { id = "chatcmpl-1", choices = new[] { new { index = 0, delta, finish_reason = (string?)null } } });

    /// <summary>I messaggi dell'ultima richiesta ricevuta, come coppie ruolo e contenuto.</summary>
    public IReadOnlyList<(string Role, string Content)> LastMessages() =>
        [.. Requests[^1].GetProperty("messages").EnumerateArray().Select(m =>
            (m.GetProperty("role").GetString()!, m.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString()! : ""))];

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        try
        {
            await _loop;
        }
        catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or OperationCanceledException)
        {
            // Chiusura.
        }

        _listener.Close();
        _stop.Dispose();
    }

    private static async Task WriteEventsAsync(HttpListenerContext context, IEnumerable<string> lines)
    {
        context.Response.ContentType = "text/event-stream";
        foreach (var line in lines)
        {
            await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes("data: " + line + "\n\n"));
            await context.Response.OutputStream.FlushAsync();
        }

        context.Response.Close();
    }

    private async Task ServeAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException)
            {
                return;
            }

            _ = Task.Run(() => HandleAsync(context));
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        try
        {
            if (context.Request.Url!.AbsolutePath == "/v1/models")
            {
                await context.Response.OutputStream.WriteAsync("{\"data\":[]}"u8.ToArray());
                context.Response.Close();
                return;
            }

            using var body = await JsonDocument.ParseAsync(context.Request.InputStream);
            lock (Requests)
            {
                Requests.Add(body.RootElement.Clone());
            }

            if (_replies.TryDequeue(out var reply))
            {
                await reply(context);
            }
            else
            {
                context.Response.StatusCode = 500;
                await context.Response.OutputStream.WriteAsync("{\"error\":{\"message\":\"nessuna risposta in coda\"}}"u8.ToArray());
                context.Response.Close();
            }
        }
        catch (Exception e) when (e is HttpListenerException or IOException or ObjectDisposedException)
        {
            // Il client ha chiuso la connessione.
        }
    }
}
