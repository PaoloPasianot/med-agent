using System.Text.Json;
using System.Text.Json.Nodes;
using MedAgent.Core.Records;

namespace MedAgent.Core.Tests;

/// <summary>
/// La scrittura guidata .NET confrontata con quella Python che oggi funziona (FR-243): gli stessi
/// comandi, con una tastiera finta, devono lasciare lo stesso stato, gli stessi messaggi e gli
/// stessi tasti battuti. I casi li scrive Dati/genera_schede.py da pacchetto/tastiera.py.
/// </summary>
[TestClass]
public sealed class GuidedTypingTests
{
    private static readonly JsonNode Cases = RecordTests.Cases["battitura"]!;

    private sealed class FakeKeyboard : IKeyboard
    {
        public List<(string Kind, string Value)> Typed { get; } = [];

        public int Beeps { get; private set; }

        public bool Released { get; set; } = true;

        public string Program { get; set; } = "gestionale.exe";

        public string Title { get; set; } = "Cartella clinica";

        public string? Error { get; set; }

        public void Type(string text)
        {
            if (Error is not null)
            {
                throw new KeyboardException(Error);
            }

            Typed.Add(("testo", text));
        }

        public void Press(string key)
        {
            if (Error is not null)
            {
                throw new KeyboardException(Error);
            }

            Typed.Add(("tasto", key));
        }

        public bool WaitForModifiersReleased() => Released;

        public (string Program, string Title) Foreground() => (Program, Title);

        public void Beep() => Beeps++;
    }

    private static TypingEntry Entry(JsonNode node) => new(
        node["riga"]!.GetValue<int>(), (string)node["nome"]!, (string)node["risultato"]!, (string)node["unita"]!, (string)node["riferimento"]!,
        (string)node["data"]!);

    private static List<TypingEntry> Entries(JsonNode node) => [.. node.AsArray().Select(n => Entry(n!))];

    private static JsonObject State(TypingStatus status) => new()
    {
        ["attiva"] = status.ActiveId,
        ["indice"] = status.Index,
        ["totale"] = status.Total,
        ["scritti"] = new JsonArray([.. status.WrittenRows.Select(r => (JsonNode?)r)]),
        ["righe"] = new JsonArray([.. status.Rows.Select(r => (JsonNode?)r)]),
        ["modello"] = status.Template,
        ["programma"] = status.Program,
        ["messaggio"] = status.Message,
        ["esito"] = status.Outcome,
        ["versione"] = status.Version,
        ["titolo_con_paziente"] = status.TitleHasPatient,
        ["prossima"] = status.Next is null
            ? null
            : new JsonObject { ["nome"] = status.Next.Name, ["riga"] = status.Next.Row, ["battuto"] = status.NextPreview },
    };

    [TestMethod]
    [Description("FR-243: i modelli di battitura accettati e rifiutati, con gli stessi motivi.")]
    public void Modelli_di_battitura()
    {
        foreach (var item in Cases["modelli"]!.AsArray())
        {
            var template = (string)item![0]!;
            string? cleaned = null, error = null;
            try
            {
                cleaned = TypingTemplate.Validate(template);
            }
            catch (RecordException e)
            {
                error = e.Message;
            }

            Assert.AreEqual((string?)item[1], cleaned, $"modello «{template}»");
            Assert.AreEqual((string?)item[2], error, $"modello «{template}»");
        }

        foreach (var (template, _) in TypingTemplate.Suggested)
        {
            Assert.AreEqual(template, TypingTemplate.Validate(template));
        }
    }

    [TestMethod]
    [Description("FR-243: cosa si batte per una voce, anche con valori sporchi (a capo, caratteri di controllo).")]
    public void Passi_e_anteprima()
    {
        foreach (var item in Cases["passi"]!.AsArray())
        {
            var (template, entry) = ((string)item!["modello"]!, Entry(item["voce"]!));
            var steps = new JsonArray([.. TypingTemplate.Steps(template, entry)
                .Select(s => (JsonNode?)new JsonArray(s.IsKey ? "tasto" : "testo", s.Value))]);
            Assert.IsNull(RecordTests.Difference(item["passi"], steps), $"{template} / {entry.Name}");
            Assert.AreEqual((string)item["anteprima"]!, TypingTemplate.Preview(template, entry));
        }
    }

    [TestMethod]
    [Description("FR-243: i tasti globali riconosciuti (modificatori e codice di Windows) e quelli rifiutati.")]
    public void Tasti_globali()
    {
        foreach (var item in Cases["tasti"]!.AsArray())
        {
            var combination = (string)item![0]!;
            (int Modifiers, int Key)? parsed = null;
            try
            {
                parsed = Hotkey.Parse(combination);
            }
            catch (RecordException)
            {
            }

            if (item[1] is JsonArray expected)
            {
                Assert.AreEqual((expected[0]!.GetValue<int>(), expected[1]!.GetValue<int>()), parsed, combination);
            }
            else
            {
                Assert.IsNull(parsed, $"«{combination}» andava rifiutato");
            }
        }

        foreach (var item in Cases["mostra"]!.AsArray())
        {
            Assert.AreEqual((string)item![1]!, Hotkey.Display((string)item[0]!));
        }
    }

    [TestMethod]
    [Description("FR-243: il nome del paziente nel titolo della finestra: sì, no, non si può dire.")]
    public void Nome_nel_titolo()
    {
        foreach (var item in Cases["titoli"]!.AsArray())
        {
            Assert.AreEqual(item![2]?.GetValue<bool>(), GuidedTyping.NameInTitle((string?)item[0], (string?)item[1]), item.ToJsonString());
        }
    }

    [TestMethod]
    [Description("FR-243: le regole della scrittura (paziente controllato, un solo programma, tasti rilasciati, salta e indietro, scheda che cambia) danno lo stesso stato della versione Python, passo per passo.")]
    public void Stesse_regole_della_versione_Python()
    {
        var steps = 0;
        foreach (var scenario in Cases["scritture"]!.AsArray())
        {
            var keyboard = new FakeKeyboard();
            var typing = new GuidedTyping(keyboard);
            var changes = 0;
            typing.Changed += (_, _) => changes++;
            foreach (var step in scenario!["passi"]!.AsArray())
            {
                var command = step!["comando"]!.AsArray();
                var where = $"{(string)scenario["nome"]!}, passo {step.GetElementIndex()}: {command.ToJsonString()}";
                string? error = null;
                try
                {
                    switch ((string)command[0]!)
                    {
                        case "tastiera":
                            foreach (var (key, value) in command[1]!.AsObject())
                            {
                                switch (key)
                                {
                                    case "liberi": keyboard.Released = value!.GetValue<bool>(); break;
                                    case "programma": keyboard.Program = (string)value!; break;
                                    case "titolo": keyboard.Title = (string)value!; break;
                                    default: keyboard.Error = (string?)value; break;
                                }
                            }

                            break;
                        case "attiva":
                            var patient = command[4] is JsonObject p
                                ? new RecordPatient { Name = (string?)p["nome"], FiscalCode = (string?)p["codice_fiscale"] }
                                : null;
                            typing.Activate((string)command[1]!, Entries(command[2]!), (string)command[3]!, patient, (string)command[5]!, command[6]!.GetValue<bool>());
                            break;
                        case "aggiorna": typing.Update(Entries(command[1]!), (string)command[2]!); break;
                        case "vai": typing.GoTo(command[1]!.GetValue<int>()); break;
                        case "premi": typing.Press(); break;
                        case "salta": typing.Skip(); break;
                        case "indietro": typing.Back(); break;
                        case "sblocca": typing.Unlock(); break;
                        case "ferma": typing.Stop(); break;
                        default: Assert.Fail("comando sconosciuto: " + where); break;
                    }
                }
                catch (RecordException e)
                {
                    error = e.Message;
                }

                Assert.AreEqual((string?)step["errore"], error, where);
                Assert.IsNull(RecordTests.Difference(step["stato"], State(typing.Status())), where);
                var typed = new JsonArray([.. keyboard.Typed.Select(t => (JsonNode?)new JsonArray(t.Kind, t.Value))]);
                Assert.IsNull(RecordTests.Difference(step["battuto"], typed), where);
                Assert.AreEqual(step["suoni"]!.GetValue<int>(), keyboard.Beeps, where);
                steps++;
            }

            Assert.IsGreaterThan(0, changes, "la finestra va avvisata dei cambiamenti");
        }

        Assert.IsGreaterThanOrEqualTo(60, steps);
    }

    [TestMethod]
    [Description("FR-243: ogni valore scritto finisce nel registro, con documento, paziente, voce, tasti battuti e programma; un tasto rifiutato no.")]
    public void Ogni_scrittura_finisce_nel_registro()
    {
        var home = Directory.CreateTempSubdirectory("medagent-registro-").FullName;
        try
        {
            var paths = new Configuration.AppPaths(home);
            var keyboard = new FakeKeyboard { Title = "Millewin - Rossi Mario" };
            var typing = new GuidedTyping(keyboard, new WriteLog(paths));
            typing.Activate(
                "a1",
                [new TypingEntry(0, "Emoglobina", "13,8"), new TypingEntry(3, "Glicemia", "92")],
                "{risultato}{TAB}",
                new RecordPatient { Name = "ROSSI MARIO", FiscalCode = "RSSMRA50E03H501S" },
                "esami.pdf",
                patientChecked: true);

            typing.Press();
            keyboard.Program = "winword.exe";
            typing.Press();

            var file = Directory.GetFiles(paths.WriteLogDirectory, "*.jsonl").Single();
            StringAssert.Matches(Path.GetFileName(file), new System.Text.RegularExpressions.Regex(@"^\d{4}-\d{2}\.jsonl$"));
            var line = JsonDocument.Parse(File.ReadAllLines(file).Single()).RootElement;
            Assert.AreEqual("scritto", line.GetProperty("azione").GetString());
            Assert.AreEqual("esami.pdf", line.GetProperty("documento").GetString());
            Assert.AreEqual("ROSSI MARIO", line.GetProperty("paziente").GetString());
            Assert.AreEqual("RSSMRA50E03H501S", line.GetProperty("codice_fiscale").GetString());
            Assert.AreEqual("Emoglobina", line.GetProperty("voce").GetString());
            Assert.AreEqual("13,8 [Tab]", line.GetProperty("battuto").GetString());
            Assert.AreEqual("gestionale.exe", line.GetProperty("programma").GetString());
            Assert.IsTrue(DateTime.TryParse(line.GetProperty("quando").GetString(), System.Globalization.CultureInfo.InvariantCulture, out _));
            Assert.AreEqual(true, typing.Status().TitleHasPatient);
        }
        finally
        {
            Directory.Delete(home, recursive: true);
        }
    }
}
