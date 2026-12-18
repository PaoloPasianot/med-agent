using System.Text.Json;
using MedAgent.Core.Diagnostics;
using MedAgent.Core.Tools;
using Microsoft.Extensions.AI;

namespace MedAgent.Core.Agents;

/// <summary>Trasforma i messaggi salvati nelle voci che l'interfaccia mostra.</summary>
internal static class Transcript
{
    public static IReadOnlyList<TranscriptItem> Build(IEnumerable<ChatMessage> history)
    {
        var items = new List<TranscriptItem>();
        var tools = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var message in history)
        {
            foreach (var content in message.Contents)
            {
                switch (content)
                {
                    case TextContent text when ToolMetadata.IsHidden(text) || text.Text.Length == 0:
                        break;
                    case TextContent text:
                        var kind = message.Role == ChatRole.User ? TranscriptKind.User : TranscriptKind.Assistant;
                        items.Add(new TranscriptItem(kind, text.Text));
                        break;
                    case TextReasoningContent { Text.Length: > 0 } reasoning:
                        items.Add(new TranscriptItem(TranscriptKind.Reasoning, reasoning.Text));
                        break;
                    case FunctionCallContent call when !tools.ContainsKey(call.CallId):
                        tools[call.CallId] = items.Count;
                        items.Add(new TranscriptItem(TranscriptKind.Tool, DescribeArguments(call), Texts.ToolDisplayName(call.Name), call.CallId));
                        break;
                    case FunctionResultContent result when tools.TryGetValue(result.CallId, out var index):
                        var output = ResultText(result);
                        items[index] = items[index] with { Result = output, IsError = IsError(output) };
                        break;
                }
            }
        }

        return items;
    }

    /// <summary>
    /// Le cose da fare come sono adesso (FR-223): l'ultimo elenco che l'agente ha scritto con successo.
    /// Sta nei messaggi salvati, così una conversazione ripresa lo ritrova.
    /// </summary>
    public static IReadOnlyList<TodoItem> Todos(IEnumerable<ChatMessage> history)
    {
        IReadOnlyList<TodoItem> current = [];
        var written = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var content in history.SelectMany(message => message.Contents))
        {
            switch (content)
            {
                case FunctionCallContent { Name: TodoList.WriteTool } call:
                    written[call.CallId] = Argument(call, TodoList.ContentArgument);
                    break;
                case FunctionResultContent result when written.TryGetValue(result.CallId, out var text) && !IsError(ResultText(result)):
                    current = TodoList.Parse(text);
                    break;
            }
        }

        return current;
    }

    /// <summary>Gli argomenti di una chiamata come li legge il medico: il comando, il percorso; altrimenti il JSON.</summary>
    public static string DescribeArguments(FunctionCallContent call)
    {
        if (call.Arguments is not { Count: > 0 } arguments)
        {
            return "";
        }

        foreach (var key in (ReadOnlySpan<string>)["command", "path", TodoList.ContentArgument])
        {
            if (arguments.ContainsKey(key))
            {
                return Argument(call, key);
            }
        }

        return JsonSerializer.Serialize(arguments, AIJsonUtilities.DefaultOptions);
    }

    public static string Argument(FunctionCallContent call, string name) =>
        call.Arguments is not null && call.Arguments.TryGetValue(name, out var value)
            ? value switch
            {
                null => "",
                string text => text,
                JsonElement { ValueKind: JsonValueKind.String } element => element.GetString() ?? "",
                JsonElement element => element.GetRawText(),
                _ => value.ToString() ?? "",
            }
            : "";

    public static string ResultText(FunctionResultContent result) => result.Result switch
    {
        null => "",
        string text => text,
        JsonElement { ValueKind: JsonValueKind.String } element => element.GetString() ?? "",
        JsonElement element => element.GetRawText(),
        var other => other.ToString() ?? "",
    };

    /// <summary>Gli strumenti riportano gli errori come testo che comincia con "Errore:".</summary>
    public static bool IsError(string result) =>
        result.StartsWith("Errore:", StringComparison.Ordinal)
        || result.StartsWith("Error:", StringComparison.Ordinal)
        || result.StartsWith("Tool call invocation rejected", StringComparison.Ordinal);
}
