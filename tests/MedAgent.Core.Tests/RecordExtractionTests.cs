using MedAgent.Core.Models;
using MedAgent.Core.Records;
using MedAgent.Core.Tools;
using Microsoft.Extensions.DependencyInjection;

namespace MedAgent.Core.Tests;

/// <summary>Dal file alla scheda, con il modello (FR-240): le richieste al motore e quel che se ne ricava.</summary>
[TestClass]
public sealed class RecordExtractionTests
{
    private const string Report = """
        LABORATORIO ANALISI SAN GIUSTO
        Paziente: VERDI ANNA   nata il 14/02/1943   CF VRDNNA43B54X000O
        Data del referto: 03/11/2026

        Glicemia            92     mg/dL    70 - 100
        Creatinina          1,48   mg/dL    0,70 - 1,20
        """;

    private const string Answer = """
        TIPO: esami di laboratorio
        DATA: 03/11/2026
        PAZIENTE: VERDI ANNA
        NATO: 14/02/1943
        STRUTTURA: LABORATORIO ANALISI SAN GIUSTO
        ESAMI:
        Glicemia | 92 | mg/dL | 70 - 100
        Creatinina | 1,48 | mg/dL | 0,70 - 1,20
        Colesterolo | 245 | mg/dL | < 200
        DIAGNOSI:
        TERAPIE:
        CONSIGLI:
        """;

    [TestMethod]
    [Description("FR-240: un pezzo che si ferma al limite di token si divide in due e si riprova, fino a tre volte e solo se è abbastanza lungo: le stesse richieste, nello stesso ordine, della versione Python.")]
    public async Task Trascrizione_a_pezzi_come_Python()
    {
        foreach (var item in RecordTests.Cases["trascrizioni"]!.AsArray())
        {
            var threshold = item!["soglia"]!.GetValue<long>();
            var asked = new List<int>();

            Task<(string Response, bool Truncated)> AskAsync(string piece, CancellationToken token)
            {
                asked.Add(piece.Length);
                var first = piece.Split('\n').Select(line => line.Trim()).FirstOrDefault(line => line.Length > 0) ?? "";
                return Task.FromResult(($"ESAMI:\nPezzo {asked.Count} | {piece.Length}\nDIAGNOSI:\n{first}", piece.Length > threshold));
            }

            var (voices, truncated) = await RecordExtractor.TranscribeAsync(
                (string)item["testo"]!, AskAsync, item["massimo"]!.GetValue<int>(), CancellationToken.None);

            var where = $"massimo {item["massimo"]}, soglia {threshold}";
            CollectionAssert.AreEqual(item["chiesti"]!.AsArray().Select(n => n!.GetValue<int>()).ToList(), asked, where);
            Assert.AreEqual(item["troncato"]!.GetValue<bool>(), truncated, where);
            Assert.IsNull(RecordTests.Difference(item["voci"], RecordTests.Voices(voices)), where);
        }
    }

    [TestMethod]
    [Description("FR-240: la richiesta al motore è quella di pacchetto/estrai (compito e sistema del pacchetto, temperatura zero, 2500 token, nessuno strumento); ogni voce trascritta è controllata sul testo e una voce inventata è segnata.")]
    public async Task Dal_documento_alla_scheda()
    {
        await using var home = new TestHome();
        var path = home.WriteFile("esami.txt", Report);
        home.Engine.ReplyText(Answer, reasoning: "ragiono");
        var lines = new List<int>();

        var extracted = await home.Services.GetRequiredService<IRecordExtractor>().ExtractAsync(path, lines.Add);

        var request = home.Engine.Requests.Single();
        Assert.AreEqual(2500, request.GetProperty("max_tokens").GetInt32());
        Assert.AreEqual(0d, request.GetProperty("temperature").GetDouble());
        Assert.IsFalse(request.TryGetProperty("tools", out _), "per la trascrizione il modello non ha strumenti");
        var messages = home.Engine.LastMessages();
        Assert.HasCount(2, messages);
        Assert.AreEqual(("system", File.ReadAllText(PackageFile("compiti", "scheda-sistema.md")).Trim()), messages[0]);
        Assert.AreEqual("user", messages[1].Role);
        Assert.AreEqual(
            File.ReadAllText(PackageFile("compiti", "scheda.md")).Replace("{{ testo }}", TranscriptionParser.ForModel(Report), StringComparison.Ordinal),
            messages[1].Content);

        var record = extracted.Record;
        Assert.AreEqual(Report, extracted.Text);
        Assert.AreEqual("esami.txt", record.Document.File);
        Assert.AreEqual("testo", record.Document.Format);
        Assert.AreEqual("VERDI ANNA", record.Patient.Name);
        Assert.AreEqual("VRDNNA43B54X000O", record.Patient.FiscalCode);
        Assert.AreEqual("F", record.Patient.Sex);
        Assert.AreEqual("2026-11-03", record.Document.DateIso);
        CollectionAssert.AreEqual(
            new[] { ("Glicemia", RecordCheck.Ok), ("Creatinina", RecordCheck.Ok), ("Colesterolo", RecordCheck.Missing) },
            record.Exams.Select(e => (e.Name, e.Check)).ToArray());
        Assert.AreEqual(true, record.Exams[1].OutOfRange);
        Assert.IsFalse(record.Warnings.Contains(RecordExtractor.TruncatedNote));
        Assert.IsNotEmpty(lines);
        Assert.AreEqual(Answer.Count(c => c == '\n'), lines[^1], "le righe trascritte si contano mentre arrivano");
    }

    [TestMethod]
    [Description("FR-240, FR-212: le schede le trascrive sempre il modello veloce, anche quando per la chat il medico ha scelto il clinico.")]
    public async Task Le_schede_usano_sempre_il_modello_veloce()
    {
        await using var home = new TestHome(options =>
        {
            options.Model.ModelId = "clinico";
            options.Model.RecordsModelId = "medgemma-2-e4b";
        });
        home.Engine.ReplyText(Answer).ReplyText("Ciao.");

        await home.Services.GetRequiredService<IRecordExtractor>().ExtractAsync(home.WriteFile("esami.txt", Report));
        await (await home.NewConversationAsync()).SendAsync("ciao").CollectAsync();

        Assert.AreEqual("medgemma-2-e4b", home.Engine.Requests[0].GetProperty("model").GetString());
        Assert.AreEqual("clinico", home.Engine.Requests[1].GetProperty("model").GetString());
    }

    [TestMethod]
    [Description("FR-240: se la risposta resta a metà anche dopo le divisioni, la scheda lo dice negli avvisi.")]
    public async Task Una_risposta_troncata_e_segnalata()
    {
        await using var home = new TestHome();
        var path = home.WriteFile("esami.txt", Report);
        home.Engine.ReplyText("ESAMI:\nGlicemia | 92 | mg/dL | 70 - 100\nCreatin", finish: "length");

        var extracted = await home.Services.GetRequiredService<IRecordExtractor>().ExtractAsync(path);

        Assert.HasCount(1, home.Engine.Requests, "un documento corto non si divide");
        CollectionAssert.Contains(extracted.Record.Warnings.ToList(), RecordExtractor.TruncatedNote);
    }

    [TestMethod]
    [Description("FR-240: un documento lungo va al modello a pezzi e le voci si riuniscono; un pezzo troncato si divide in due e si riprova.")]
    public async Task Un_documento_lungo_va_a_pezzi()
    {
        await using var home = new TestHome();
        var paragraphs = Enumerable.Range(1, 60).Select(i => $"Esame numero {i}      {i},5   mg/dL   0 - 100\n" + string.Concat(Enumerable.Repeat("riga di commento del laboratorio\n", 5)));
        var text = string.Join("\n", paragraphs);
        Assert.IsGreaterThan(RecordExtractor.MaxCharsPerRequest, text.Length);
        var path = home.WriteFile("lungo.txt", text);
        var pieces = TranscriptionParser.Split(TranscriptionParser.ForModel(text), RecordExtractor.MaxCharsPerRequest);
        Assert.HasCount(2, pieces);
        var halves = TranscriptionParser.Split(pieces[0], (pieces[0].Length / 2) + 200);
        home.Engine.ReplyText("ESAMI:\nEsame numero 1 | 1,5 | mg/dL | 0 - 100", finish: "length");
        home.Engine.ReplyText("PAZIENTE: ROSSI MARIO\nESAMI:\nEsame numero 1 | 1,5 | mg/dL | 0 - 100\nEsame numero 2 | 2,5 | mg/dL | 0 - 100");
        home.Engine.ReplyText("ESAMI:\nEsame numero 30 | 30,5 | mg/dL | 0 - 100");
        home.Engine.ReplyText("ESAMI:\nEsame numero 60 | 60,5 | mg/dL | 0 - 100\nEsame numero 1 | 1,5 | mg/dL | 0 - 100");

        var extracted = await home.Services.GetRequiredService<IRecordExtractor>().ExtractAsync(path);

        Assert.HasCount(4, home.Engine.Requests);
        var sent = home.Engine.Requests.Select(r => r.GetProperty("messages")[1].GetProperty("content").GetString()!).ToList();
        StringAssert.Contains(sent[0], pieces[0]);
        StringAssert.Contains(sent[1], halves[0]);
        Assert.IsFalse(sent[1].Contains(halves[1], StringComparison.Ordinal));
        StringAssert.Contains(sent[2], halves[1]);
        StringAssert.Contains(sent[3], pieces[1]);
        Assert.AreEqual(
            "Esame numero 1, Esame numero 2, Esame numero 30, Esame numero 60",
            string.Join(", ", extracted.Record.Exams.Select(e => e.Name)),
            "le voci dei pezzi si uniscono senza doppioni; la risposta troncata è stata rifatta");
        Assert.AreEqual("ROSSI MARIO", extracted.Record.Patient.Name);
        Assert.IsFalse(extracted.Record.Warnings.Contains(RecordExtractor.TruncatedNote));
    }

    [TestMethod]
    [Description("FR-240: il compito nella cartella di MedAgent, se c'è e contiene {{ testo }}, prende il posto di quello incluso; uno senza segnaposto è ignorato.")]
    public async Task Il_compito_si_puo_ritoccare()
    {
        await using var home = new TestHome();
        var path = home.WriteFile("esami.txt", Report);
        Directory.CreateDirectory(home.Paths.TasksDirectory);
        File.WriteAllText(Path.Combine(home.Paths.TasksDirectory, "scheda.md"), "MIO COMPITO\n{{ testo }}\nFINE");
        File.WriteAllText(Path.Combine(home.Paths.TasksDirectory, "scheda-sistema.md"), "  Sistema mio.  \n");
        var extractor = home.Services.GetRequiredService<IRecordExtractor>();

        home.Engine.ReplyText(Answer);
        await extractor.ExtractAsync(path);
        Assert.AreEqual(("system", "Sistema mio."), home.Engine.LastMessages()[0]);
        Assert.AreEqual("MIO COMPITO\n" + TranscriptionParser.ForModel(Report) + "\nFINE", home.Engine.LastMessages()[1].Content);

        File.WriteAllText(Path.Combine(home.Paths.TasksDirectory, "scheda.md"), "compito senza segnaposto");
        home.Engine.ReplyText(Answer);
        await extractor.ExtractAsync(path);
        StringAssert.StartsWith(home.Engine.LastMessages()[1].Content, "Documento:");
    }

    [TestMethod]
    [Description("FR-240: modello spento e documento illeggibile sono due errori diversi, così la coda sa se riprovare.")]
    public async Task Gli_errori_si_distinguono()
    {
        await using var home = new TestHome(options => options.Model.Port = FakeEngine.FreePort());
        var extractor = home.Services.GetRequiredService<IRecordExtractor>();

        var model = await Assert.ThrowsExactlyAsync<ModelException>(() => extractor.ExtractAsync(home.WriteFile("esami.txt", Report)));
        Assert.AreEqual(ModelErrorKind.Unreachable, model.Kind);

        await Assert.ThrowsExactlyAsync<DocumentReadException>(() => extractor.ExtractAsync(Path.Combine(home.Work, "manca.txt")));
    }

    private static string PackageFile(params string[] parts)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "pacchetto")))
        {
            directory = directory.Parent;
        }

        Assert.IsNotNull(directory, "la cartella pacchetto/ non si trova");
        return Path.Combine([directory.FullName, "pacchetto", .. parts]);
    }
}
