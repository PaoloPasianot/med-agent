using System.Text.Json;
using System.Text.Json.Nodes;
using MedAgent.Core.Records;

namespace MedAgent.Core.Tests;

/// <summary>
/// La scheda .NET confrontata con quella Python che oggi funziona (FR-240). I casi stanno in
/// Dati/schede.json, scritto da Dati/genera_schede.py a partire da pacchetto/scheda.py: ogni caso
/// ha gli ingressi e quello che scheda.py ne ricava, e qui si deve ottenere lo stesso.
/// </summary>
[TestClass]
public sealed class RecordTests
{
    internal static readonly JsonNode Cases = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Dati", "schede.json")))!;
    private static readonly DateOnly Today = DateOnly.Parse(Cases["oggi"]!.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>La prima differenza tra due alberi JSON, o <c>null</c> se sono uguali. L'ordine delle
    /// chiavi non conta; i numeri si confrontano come numeri (138 e 138.0 sono uguali).</summary>
    internal static string? Difference(JsonNode? expected, JsonNode? actual, string path = "")
    {
        switch (expected, actual)
        {
            case (null, null):
                return null;
            case (JsonObject e, JsonObject a):
                foreach (var key in e.Select(p => p.Key).Union(a.Select(p => p.Key)).Order(StringComparer.Ordinal))
                {
                    if (!e.ContainsKey(key) || !a.ContainsKey(key))
                    {
                        return $"{path}.{key}: {(e.ContainsKey(key) ? "manca" : "in più")}";
                    }

                    if (Difference(e[key], a[key], path + "." + key) is { } inner)
                    {
                        return inner;
                    }
                }

                return null;
            case (JsonArray e, JsonArray a):
                if (e.Count != a.Count)
                {
                    return $"{path}: attesi {e.Count} elementi, trovati {a.Count}: {a.ToJsonString()}";
                }

                return Enumerable.Range(0, e.Count).Select(i => Difference(e[i], a[i], $"{path}[{i}]")).FirstOrDefault(d => d is not null);
            case (JsonValue e, JsonValue a):
                var (ke, ka) = (e.GetValueKind(), a.GetValueKind());
                var same = ke == JsonValueKind.Number && ka == JsonValueKind.Number
                    ? Math.Abs(Number(e) - Number(a)) < 1e-9
                    : ke == ka && e.ToJsonString() == a.ToJsonString();
                return same ? null : $"{path}: atteso {e.ToJsonString()}, trovato {a.ToJsonString()}";
            default:
                return $"{path}: atteso {expected?.ToJsonString() ?? "null"}, trovato {actual?.ToJsonString() ?? "null"}";
        }
    }

    /// <summary>Il numero di un valore JSON, che sia stato letto da un file o costruito qui con un intero.</summary>
    private static double Number(JsonValue value) => double.Parse(value.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture);

    internal static JsonObject Voices(Transcription t) => new()
    {
        ["TIPO"] = t.Type, ["DATA"] = t.Date, ["PAZIENTE"] = t.Patient, ["NATO"] = t.Born, ["STRUTTURA"] = t.Facility,
        ["ESAMI"] = new JsonArray([.. t.Exams.Select(x => (JsonNode?)x)]), ["DIAGNOSI"] = new JsonArray([.. t.Diagnoses.Select(x => (JsonNode?)x)]),
        ["TERAPIE"] = new JsonArray([.. t.Therapies.Select(x => (JsonNode?)x)]), ["CONSIGLI"] = new JsonArray([.. t.Advice.Select(x => (JsonNode?)x)]),
    };

    private static Transcription FromVoices(JsonNode node)
    {
        var t = new Transcription
        {
            Type = (string?)node["TIPO"], Date = (string?)node["DATA"], Patient = (string?)node["PAZIENTE"], Born = (string?)node["NATO"],
            Facility = (string?)node["STRUTTURA"],
        };
        foreach (var (key, list) in (ReadOnlySpan<(string, IList<string>)>)[("ESAMI", t.Exams), ("DIAGNOSI", t.Diagnoses), ("TERAPIE", t.Therapies), ("CONSIGLI", t.Advice)])
        {
            foreach (var line in node[key]!.AsArray())
            {
                list.Add(line!.GetValue<string>());
            }
        }

        return t;
    }

    [TestMethod]
    [Description("FR-240: su ogni caso di riferimento (i documenti finti del pacchetto e i casi scritti apposta) le voci lette dalla risposta del modello, la scheda e le voci da controllare sono quelle di scheda.py.")]
    public void La_scheda_e_quella_di_Python()
    {
        var cases = Cases["casi"]!.AsArray();
        Assert.IsGreaterThanOrEqualTo(25, cases.Count);
        var exams = 0;
        foreach (var c in cases)
        {
            var name = c!["nome"]!.GetValue<string>();
            var voices = TranscriptionParser.Parse(c["risposta"]!.GetValue<string>());
            Assert.IsNull(Difference(c["voci"], Voices(voices)), $"{name}: voci");

            var record = RecordBuilder.Compose(
                voices, c["testo"]!.GetValue<string>(), c["formato"]!.GetValue<string>(),
                c["note"]!.AsArray().Select(n => n!.GetValue<string>()), c["ocr"]!.GetValue<bool>(), Today);
            Assert.IsNull(Difference(c["scheda"], JsonNode.Parse(record.ToJson())), $"{name}: scheda");

            var doubts = new JsonArray([.. RecordBuilder.ToCheck(record).Select(d => (JsonNode?)new JsonArray(d.Section, d.Item, d.Reason))]);
            Assert.IsNull(Difference(c["da_controllare"], doubts), $"{name}: da controllare");

            // La scheda salvata si rilegge uguale.
            Assert.IsNull(Difference(JsonNode.Parse(record.ToJson()), JsonNode.Parse(DocumentRecord.FromJson(record.ToJson()).ToJson())), $"{name}: rilettura");
            exams += record.Exams.Count;
        }

        Assert.IsGreaterThan(150, exams);
    }

    [TestMethod]
    [Description("FR-240: intervalli di riferimento e numeri all'italiana si leggono come in scheda.py.")]
    public void Intervalli_e_numeri()
    {
        foreach (var pair in Cases["intervalli"]!.AsArray())
        {
            var text = pair![0]!.GetValue<string>();
            var range = ReferenceRange.Parse(text);
            JsonNode? actual = range is null ? null : new JsonArray(range.Min, range.Max, range.Inclusive);
            Assert.IsNull(Difference(pair[1], actual), $"intervallo \"{text}\"");
        }

        foreach (var pair in Cases["numeri"]!.AsArray())
        {
            var text = pair![0]!.GetValue<string>();
            Assert.IsNull(Difference(pair[1], RecordText.Number(text) is { } n ? JsonValue.Create(n) : null), $"numero \"{text}\"");
        }

        Assert.AreEqual(true, ReferenceRange.IsOutside(100, ReferenceRange.Parse("< 100")));
        Assert.AreEqual(false, ReferenceRange.IsOutside(100, ReferenceRange.Parse("<= 100")));
        Assert.IsNull(ReferenceRange.IsOutside(null, ReferenceRange.Parse("< 100")));
        Assert.IsNull(ReferenceRange.IsOutside(5, null));
    }

    [TestMethod]
    [Description("FR-240: il codice fiscale: carattere di controllo, data di nascita e sesso, ricerca nel testo, come in scheda.py.")]
    public void Codice_fiscale()
    {
        foreach (var c in Cases["codici"]!.AsArray())
        {
            var code = c!["cf"]!.GetValue<string>();
            Assert.AreEqual(c["valido"]!.GetValue<bool>(), FiscalCode.IsValid(code), code);
            if (c["nascita"] is JsonArray expected)
            {
                var (birth, sex) = FiscalCode.Birth(code, Today);
                Assert.IsNull(Difference(expected, new JsonArray(birth?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), sex)), code);
            }
            else
            {
                Assert.IsFalse(FiscalCode.HasShape(code), code);
            }
        }

        foreach (var pair in Cases["nel_testo"]!.AsArray())
        {
            Assert.IsNull(Difference(pair![1], new JsonArray([.. FiscalCode.FindAll(pair[0]!.GetValue<string>()).Select(x => (JsonNode?)x)])), pair[0]!.GetValue<string>());
        }
    }

    [TestMethod]
    [Description("FR-240: il taglio dei documenti lunghi, il testo alleggerito per il modello e l'unione delle parti, come in scheda.py.")]
    public void Pezzi_e_unione()
    {
        foreach (var c in Cases["pezzi"]!.AsArray())
        {
            var pieces = TranscriptionParser.Split(c!["testo"]!.GetValue<string>(), c["massimo"]!.GetValue<int>());
            Assert.IsNull(Difference(c["pezzi"], new JsonArray([.. pieces.Select(x => (JsonNode?)x)])), $"pezzi con massimo {c["massimo"]}");
        }

        foreach (var pair in Cases["per_il_modello"]!.AsArray())
        {
            Assert.AreEqual(pair![1]!.GetValue<string>(), TranscriptionParser.ForModel(pair[0]!.GetValue<string>()));
        }

        foreach (var c in Cases["unioni"]!.AsArray())
        {
            var merged = TranscriptionParser.Merge(c!["parti"]!.AsArray().Select(p => FromVoices(p!)));
            Assert.IsNull(Difference(c["unite"], Voices(merged)), "unione");
        }
    }

    [TestMethod]
    [Description("FR-242: la correzione a mano di un risultato tiene quello letto e ricalcola numero e fuori intervallo, come in scheda.py.")]
    public void Correzione_di_un_esame()
    {
        var options = new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };
        foreach (var c in Cases["correzioni"]!.AsArray())
        {
            var exam = c!["esame"].Deserialize<RecordExam>()!;
            var corrected = RecordBuilder.CorrectExam(exam, c["risultato"]!.GetValue<string>());
            var expected = c["corretto"]!.AsObject();
            var actual = JsonSerializer.SerializeToNode(corrected)!.AsObject();

            // scheda.py scrive sempre le chiavi; qui quelle senza valore si confrontano come null.
            foreach (var key in expected.Select(p => p.Key).Where(k => !actual.ContainsKey(k)).ToList())
            {
                actual[key] = null;
            }

            Assert.IsNull(Difference(expected, actual), $"correzione con \"{c["risultato"]}\"");
        }

        Assert.IsGreaterThanOrEqualTo(5, Cases["correzioni"]!.AsArray().Count);
        _ = options;
    }
}
