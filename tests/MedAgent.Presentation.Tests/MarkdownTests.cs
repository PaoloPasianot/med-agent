using MedAgent.Presentation.Markdown;

namespace MedAgent.Presentation.Tests;

[TestClass]
public sealed class MarkdownTests
{
    private static string Show(IEnumerable<MarkdownInline> inlines) =>
        string.Concat(inlines.Select(i => (i.Bold ? "B" : "") + (i.Italic ? "I" : "") + (i.Code ? "C" : "") + "[" + i.Text + "]"));

    [TestMethod]
    [Description("FR-201: grassetto, corsivo, codice e collegamenti dentro una riga; i segni non chiusi restano testo.")]
    [DataRow("L'emoglobina è **9,8 g/dL**, bassa.", "[L'emoglobina è ]B[9,8 g/dL][, bassa.]")]
    [DataRow("Valore *alto* e __importante__", "[Valore ]I[alto][ e ]B[importante]")]
    [DataRow("***molto***", "BI[molto]")]
    [DataRow("Usa `leggi \"file.pdf\"` poi **`ok`**", "[Usa ]C[leggi \"file.pdf\"][ poi ]BC[ok]")]
    [DataRow("2 * 3 = 6 e file_di_prova.txt", "[2 * 3 = 6 e file_di_prova.txt]")]
    [DataRow("sta arrivando **gras", "[sta arrivando **gras]")]
    [DataRow("codice `aperto", "[codice `aperto]")]
    [DataRow("vedi [le linee guida](https://esempio.it/lg)", "[vedi le linee guida (https://esempio.it/lg)]")]
    [DataRow(@"costa 5\*2 e \_così\_", "[costa 5*2 e _così_]")]
    public void Legge_gli_stili_in_linea(string text, string expected) => Assert.AreEqual(expected, Show(MarkdownParser.ParseInlines(text)));

    [TestMethod]
    [Description("FR-201: titoli, paragrafi, elenchi annidati e numerati, citazioni, righe, codice, tabelle.")]
    public void Legge_i_blocchi()
    {
        var blocks = MarkdownParser.Parse("""
            ## Valori fuori norma

            Due valori sono **bassi**:
            vanno ricontrollati.

            - Emoglobina: 9,8 g/dL
              (12-16)
              - sotto la norma
            1. Ripetere l'emocromo
            2) Sideremia

            > Decide il medico.

            ---

            | Esame | Valore | Riferimento |
            |---|---:|:---|
            | Emoglobina | 9,8 | 12-16 |
            | **Glicemia** | 98 | 70-100 |

            ```
            leggi "esami.pdf"
              riga rientrata
            ```
            """);

        CollectionAssert.AreEqual(
            (MarkdownBlockKind[])[MarkdownBlockKind.Heading, MarkdownBlockKind.Paragraph, MarkdownBlockKind.ListItem, MarkdownBlockKind.ListItem,
                MarkdownBlockKind.ListItem, MarkdownBlockKind.ListItem, MarkdownBlockKind.Quote, MarkdownBlockKind.Rule, MarkdownBlockKind.Table,
                MarkdownBlockKind.CodeBlock],
            blocks.Select(b => b.Kind).ToArray());
        Assert.AreEqual(2, blocks[0].Level);
        Assert.AreEqual("Valori fuori norma", blocks[0].PlainText);
        Assert.AreEqual("[Due valori sono ]B[bassi][:\nvanno ricontrollati.]", Show(blocks[1].Inlines));
        Assert.AreEqual(("•", 0, "Emoglobina: 9,8 g/dL (12-16)"), (blocks[2].Marker, blocks[2].Level, blocks[2].PlainText));
        Assert.AreEqual(("•", 1, "sotto la norma"), (blocks[3].Marker, blocks[3].Level, blocks[3].PlainText));
        Assert.AreEqual(("1.", "Ripetere l'emocromo"), (blocks[4].Marker, blocks[4].PlainText));
        Assert.AreEqual(("2.", "Sideremia"), (blocks[5].Marker, blocks[5].PlainText));
        Assert.AreEqual("Decide il medico.", blocks[6].PlainText);
        var rows = blocks[8].Rows!;
        Assert.HasCount(3, rows);
        CollectionAssert.AreEqual((string[])["Glicemia", "98", "70-100"], rows[2].ToArray());
        Assert.AreEqual("leggi \"esami.pdf\"\n  riga rientrata", blocks[9].PlainText);
        Assert.AreEqual(
            "Esame       Valore  Riferimento\n──────────  ──────  ───────────\nEmoglobina  9,8     12-16\nGlicemia    98      70-100",
            MarkdownParser.FormatTable(rows));
    }

    [TestMethod]
    [Description("FR-201: mentre la risposta arriva niente salta: un blocco di codice non chiuso arriva fino in fondo, il testo vuoto non dà blocchi.")]
    public void Regge_il_testo_incompleto()
    {
        Assert.IsEmpty(MarkdownParser.Parse(null));
        Assert.IsEmpty(MarkdownParser.Parse("  \n\n"));
        var open = MarkdownParser.Parse("Ecco:\n```python\nprint(1)\nprint(");
        Assert.AreEqual(MarkdownBlockKind.CodeBlock, open[1].Kind);
        Assert.AreEqual("print(1)\nprint(", open[1].PlainText);
        CollectionAssert.AreEqual((string[])["Esame", "Val"], MarkdownParser.Parse("| Esame | Val")[0].Rows![0].ToArray(), "una tabella a metà");
        Assert.AreEqual("", MarkdownParser.FormatTable([]));
    }
}
