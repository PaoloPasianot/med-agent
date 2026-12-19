using System.Text.Json;
using MedAgent.Core.Configuration;
using Microsoft.Extensions.AI;

namespace MedAgent.Core.Models;

/// <summary>Scrive la richiesta nel formato OpenAI "chat completions".</summary>
internal static class OpenAIRequestWriter
{
    public static byte[] Write(IReadOnlyCollection<ChatMessage> messages, ChatOptions? options, ModelOptions model)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("model", options?.ModelId ?? model.ModelId);
            writer.WriteBoolean("stream", true);
            writer.WriteStartObject("stream_options");
            writer.WriteBoolean("include_usage", true);
            writer.WriteEndObject();
            writer.WriteNumber("max_tokens", options?.MaxOutputTokens ?? model.MaxOutputTokens);
            if ((options?.Temperature ?? model.Temperature) is { } temperature)
            {
                writer.WriteNumber("temperature", temperature);
            }

            writer.WriteStartArray("messages");
            if (!string.IsNullOrWhiteSpace(options?.Instructions))
            {
                WriteSimple(writer, "system", options.Instructions);
            }

            // Una chiamata senza risultato (il turno si è fermato al limite di iterazioni, o è stato
            // interrotto) o un risultato senza chiamata romperebbero la richiesta: non si mandano (FR-011).
            var answered = messages.SelectMany(m => m.Contents.OfType<FunctionResultContent>()).Select(r => r.CallId).ToHashSet(StringComparer.Ordinal);
            var called = messages.SelectMany(m => m.Contents.OfType<FunctionCallContent>()).Select(c => c.CallId).ToHashSet(StringComparer.Ordinal);
            foreach (var message in messages)
            {
                WriteMessage(writer, message, answered, called);
            }

            writer.WriteEndArray();
            WriteTools(writer, options);
            writer.WriteEndObject();
        }

        return buffer.ToArray();
    }

    private static void WriteSimple(Utf8JsonWriter writer, string role, string content)
    {
        writer.WriteStartObject();
        writer.WriteString("role", role);
        writer.WriteString("content", content);
        writer.WriteEndObject();
    }

    private static void WriteMessage(Utf8JsonWriter writer, ChatMessage message, HashSet<string> answered, HashSet<string> called)
    {
        if (message.Role == ChatRole.Tool)
        {
            foreach (var result in message.Contents.OfType<FunctionResultContent>().Where(r => called.Contains(r.CallId)))
            {
                writer.WriteStartObject();
                writer.WriteString("role", "tool");
                writer.WriteString("tool_call_id", result.CallId);
                writer.WriteString("content", ResultText(result));
                writer.WriteEndObject();
            }

            return;
        }

        // Il ragionamento (TextReasoningContent) non torna mai al modello (FR-002).
        var text = string.Join("\n\n", message.Contents.OfType<TextContent>().Select(c => c.Text).Where(t => t.Length > 0));
        if (message.Role == ChatRole.Assistant)
        {
            var calls = message.Contents.OfType<FunctionCallContent>().Where(c => answered.Contains(c.CallId)).ToList();
            if (text.Length == 0 && calls.Count == 0)
            {
                return;
            }

            writer.WriteStartObject();
            writer.WriteString("role", "assistant");
            if (text.Length > 0)
            {
                writer.WriteString("content", text);
            }
            else
            {
                writer.WriteNull("content");
            }

            if (calls.Count > 0)
            {
                writer.WriteStartArray("tool_calls");
                foreach (var call in calls)
                {
                    writer.WriteStartObject();
                    writer.WriteString("id", call.CallId);
                    writer.WriteString("type", "function");
                    writer.WriteStartObject("function");
                    writer.WriteString("name", call.Name);
                    writer.WriteString("arguments", JsonSerializer.Serialize(call.Arguments, AIJsonUtilities.DefaultOptions));
                    writer.WriteEndObject();
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }

            writer.WriteEndObject();
            return;
        }

        if (text.Length > 0)
        {
            WriteSimple(writer, message.Role == ChatRole.System ? "system" : "user", text);
        }
    }

    private static string ResultText(FunctionResultContent result) => result.Result switch
    {
        null => "",
        string text => text,
        JsonElement { ValueKind: JsonValueKind.String } element => element.GetString() ?? "",
        JsonElement element => element.GetRawText(),
        var other => JsonSerializer.Serialize(other, AIJsonUtilities.DefaultOptions),
    };

    private static void WriteTools(Utf8JsonWriter writer, ChatOptions? options)
    {
        // In ordine di nome: la richiesta è identica da un turno all'altro e il motore riusa il prompt (FR-035).
        var tools = options?.Tools?.OfType<AIFunctionDeclaration>().OrderBy(t => t.Name, StringComparer.Ordinal).ToList();
        if (tools is null or { Count: 0 } || options?.ToolMode is NoneChatToolMode)
        {
            return;
        }

        writer.WriteStartArray("tools");
        foreach (var tool in tools)
        {
            writer.WriteStartObject();
            writer.WriteString("type", "function");
            writer.WriteStartObject("function");
            writer.WriteString("name", tool.Name);
            writer.WriteString("description", tool.Description);
            writer.WritePropertyName("parameters");
            tool.JsonSchema.WriteTo(writer);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteString("tool_choice", options?.ToolMode is RequiredChatToolMode ? "required" : "auto");
        if (options?.AllowMultipleToolCalls is { } multiple)
        {
            writer.WriteBoolean("parallel_tool_calls", multiple);
        }
    }
}
