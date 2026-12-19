using System.Globalization;
using System.Text;

namespace MedAgent.Core.Agents;

/// <summary>Scrive una conversazione come testo Markdown, per salvarla in un file (FR-207).</summary>
public static class ConversationExporter
{
    public static string ToMarkdown(string title, DateTimeOffset date, IEnumerable<TranscriptItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var text = new StringBuilder();
        text.Append("# ").AppendLine(string.IsNullOrWhiteSpace(title) ? "Conversazione" : title.Trim());
        text.AppendLine().Append(CultureInfo.CurrentCulture, $"*MedAgent, {date.LocalDateTime:g}*").AppendLine();
        foreach (var item in items)
        {
            switch (item.Kind)
            {
                case TranscriptKind.User:
                    text.AppendLine().AppendLine("## Medico").AppendLine().AppendLine(item.Text);
                    break;
                case TranscriptKind.Assistant:
                    text.AppendLine().AppendLine("## MedAgent").AppendLine().AppendLine(item.Text);
                    break;
                case TranscriptKind.Tool:
                    // Il ragionamento non si esporta; gli strumenti sì, perché dicono da dove viene la risposta.
                    text.AppendLine().Append(CultureInfo.InvariantCulture, $"> **{item.Title}**: `{item.Text}`").AppendLine();
                    if (!string.IsNullOrWhiteSpace(item.Result))
                    {
                        text.AppendLine().AppendLine("```").AppendLine(item.Result.Trim()).AppendLine("```");
                    }

                    break;
            }
        }

        return text.ToString();
    }
}
