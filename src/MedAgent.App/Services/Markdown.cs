using MedAgent.Presentation.Markdown;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace MedAgent.App.Services;

/// <summary>
/// Mostra il Markdown di una risposta in un <see cref="RichTextBlock"/> (FR-201): si imposta
/// <c>Markdown.Text</c> e i paragrafi vengono ricostruiti a ogni cambiamento del testo.
/// Caratteri, dimensioni e colori vengono dal tema; i numeri sotto valgono solo se il tema non li dà.
/// </summary>
public static class Markdown
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(Markdown), new PropertyMetadata("", OnTextChanged));

    private const double Indent = 16;
    private static readonly FontFamily Monospace = new("Cascadia Mono, Consolas");

    public static string GetText(DependencyObject element) => (string)element.GetValue(TextProperty);

    public static void SetText(DependencyObject element, string value) => element.SetValue(TextProperty, value);

    private static void OnTextChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not RichTextBlock view)
        {
            return;
        }

        view.Blocks.Clear();
        foreach (var block in MarkdownParser.Parse(e.NewValue as string))
        {
            view.Blocks.Add(ToParagraph(block));
        }
    }

    private static Paragraph ToParagraph(MarkdownBlock block)
    {
        var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 8) };
        switch (block.Kind)
        {
            case MarkdownBlockKind.Heading:
                paragraph.FontWeight = FontWeights.SemiBold;
                paragraph.FontSize = block.Level switch
                {
                    1 => Size("SubtitleTextBlockFontSize", 20),
                    2 => Size("BodyLargeTextBlockFontSize", 18),
                    _ => Size("BodyTextBlockFontSize", 14),
                };
                paragraph.Margin = new Thickness(0, 4, 0, 8);
                AddInlines(paragraph, block.Inlines);
                break;
            case MarkdownBlockKind.ListItem:
                paragraph.Margin = new Thickness(Indent * (block.Level + 1), 0, 0, 4);
                paragraph.TextIndent = -Indent;
                paragraph.Inlines.Add(new Run { Text = block.Marker + "\u00A0" });
                AddInlines(paragraph, block.Inlines);
                break;
            case MarkdownBlockKind.Quote:
                paragraph.Margin = new Thickness(Indent, 0, 0, 8);
                paragraph.FontStyle = Windows.UI.Text.FontStyle.Italic;
                if (Application.Current.Resources.TryGetValue("TextFillColorSecondaryBrush", out var brush) && brush is Brush secondary)
                {
                    paragraph.Foreground = secondary;
                }

                AddInlines(paragraph, block.Inlines);
                break;
            case MarkdownBlockKind.CodeBlock:
                paragraph.FontFamily = Monospace;
                AddLines(paragraph, block.PlainText);
                break;
            case MarkdownBlockKind.Table:
                // RichTextBlock non ha tabelle: colonne allineate con un carattere a larghezza fissa.
                paragraph.FontFamily = Monospace;
                AddLines(paragraph, MarkdownParser.FormatTable(block.Rows ?? []));
                break;
            case MarkdownBlockKind.Rule:
                paragraph.Inlines.Add(new Run { Text = new string('─', 24) });
                break;
            default:
                AddInlines(paragraph, block.Inlines);
                break;
        }

        return paragraph;
    }

    private static void AddInlines(Paragraph paragraph, IEnumerable<MarkdownInline> inlines)
    {
        foreach (var inline in inlines)
        {
            var lines = inline.Text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (i > 0)
                {
                    paragraph.Inlines.Add(new LineBreak());
                }

                var run = new Run { Text = lines[i] };
                if (inline.Bold)
                {
                    run.FontWeight = FontWeights.SemiBold;
                }

                if (inline.Italic)
                {
                    run.FontStyle = Windows.UI.Text.FontStyle.Italic;
                }

                if (inline.Code)
                {
                    run.FontFamily = Monospace;
                }

                paragraph.Inlines.Add(run);
            }
        }
    }

    private static void AddLines(Paragraph paragraph, string text)
    {
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                paragraph.Inlines.Add(new LineBreak());
            }

            // Gli spazi iniziali si perderebbero: si tengono come spazi che non vanno a capo.
            paragraph.Inlines.Add(new Run { Text = lines[i].Replace(' ', '\u00A0') });
        }
    }

    private static double Size(string resource, double fallback) =>
        Application.Current.Resources.TryGetValue(resource, out var value) && value is double size ? size : fallback;
}
