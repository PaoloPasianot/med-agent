using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MedAgent.Core.Records;

/// <summary>L'esito del controllo di una voce sul testo del documento.</summary>
public static class RecordCheck
{
    /// <summary>La voce è stata ritrovata nel documento.</summary>
    public const string Ok = "ok";

    /// <summary>C'è, ma non dove dovrebbe (un valore non accanto al suo esame, una frase riscritta).</summary>
    public const string Check = "controlla";

    /// <summary>Nel documento non c'è.</summary>
    public const string Missing = "assente";
}

/// <summary>
/// La scheda di un documento: quello che il modello ha trascritto, controllato voce per voce sul
/// testo (FR-240). È il formato di scambio tra chi legge i documenti e chi scriverà nel
/// gestionale; in JSON ha gli stessi nomi della scheda scritta da <c>pacchetto/scheda.py</c>.
/// Prima di usarla va sempre riletta dal medico.
/// </summary>
public sealed class DocumentRecord
{
    public const int CurrentVersion = 1;

    [JsonPropertyName("versione")]
    public int Version { get; set; } = CurrentVersion;

    [JsonPropertyName("documento")]
    public RecordDocument Document { get; set; } = new();

    [JsonPropertyName("paziente")]
    public RecordPatient Patient { get; set; } = new();

    [JsonPropertyName("esami")]
    public IList<RecordExam> Exams { get; init; } = [];

    [JsonPropertyName("diagnosi")]
    public IList<RecordStatement> Diagnoses { get; init; } = [];

    [JsonPropertyName("terapie")]
    public IList<RecordTherapy> Therapies { get; init; } = [];

    [JsonPropertyName("consigli")]
    public IList<RecordStatement> Advice { get; init; } = [];

    /// <summary>Quello che il medico deve sapere prima di fidarsi della scheda.</summary>
    [JsonPropertyName("avvisi")]
    public IList<string> Warnings { get; init; } = [];

    public string ToJson() => JsonSerializer.Serialize(this, RecordJsonContext.Default.DocumentRecord);

    public static DocumentRecord FromJson(string json) =>
        JsonSerializer.Deserialize(json, RecordJsonContext.Default.DocumentRecord) ?? throw new JsonException("La scheda è vuota.");
}

public sealed class RecordDocument
{
    [JsonPropertyName("formato")]
    public string Format { get; set; } = "";

    /// <summary>Il testo viene da una scansione: i numeri vanno confrontati con l'originale.</summary>
    [JsonPropertyName("ocr")]
    public bool Ocr { get; set; }

    [JsonPropertyName("tipo")]
    public string? Type { get; set; }

    [JsonPropertyName("data")]
    public string? Date { get; set; }

    [JsonPropertyName("struttura")]
    public string? Facility { get; set; }

    [JsonPropertyName("data_iso")]
    public string? DateIso { get; set; }

    [JsonPropertyName("file")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? File { get; set; }
}

public sealed class RecordPatient
{
    [JsonPropertyName("nome")]
    public string? Name { get; set; }

    [JsonPropertyName("nato")]
    public string? Born { get; set; }

    /// <summary>Cercato nel testo e controllato: non lo trascrive il modello.</summary>
    [JsonPropertyName("codice_fiscale")]
    public string? FiscalCode { get; set; }

    [JsonPropertyName("sesso")]
    public string? Sex { get; set; }

    [JsonPropertyName("nato_iso")]
    public string? BornIso { get; set; }
}

public sealed class RecordExam
{
    [JsonPropertyName("nome")]
    public string Name { get; set; } = "";

    [JsonPropertyName("risultato")]
    public string Result { get; set; } = "";

    [JsonPropertyName("unita")]
    public string Unit { get; set; } = "";

    [JsonPropertyName("riferimento")]
    public string Reference { get; set; } = "";

    /// <summary>Il segno con cui il laboratorio marca un valore fuori intervallo (asterischi, frecce, H, L).</summary>
    [JsonPropertyName("segno")]
    public string Sign { get; set; } = "";

    [JsonPropertyName("valore")]
    public double? Value { get; set; }

    [JsonPropertyName("fuori_intervallo")]
    public bool? OutOfRange { get; set; }

    [JsonPropertyName("verifica")]
    public string Check { get; set; } = RecordCheck.Missing;

    /// <summary>Valore lontanissimo dall'intervallo in un testo letto con l'OCR: forse manca una virgola.</summary>
    [JsonPropertyName("sospetto")]
    public bool Suspect { get; set; }

    /// <summary>Il risultato letto dal documento, se il medico lo ha poi corretto.</summary>
    [JsonPropertyName("risultato_letto")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReadResult { get; set; }

    [JsonPropertyName("corretto")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Corrected { get; set; }

    /// <summary>Il medico vuole scrivere questa voce nel gestionale. Lo decide la coda, non la trascrizione.</summary>
    [JsonPropertyName("scelto")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Chosen { get; set; }
}

/// <summary>Una diagnosi o un consiglio.</summary>
public sealed class RecordStatement
{
    [JsonPropertyName("testo")]
    public string Text { get; set; } = "";

    [JsonPropertyName("verifica")]
    public string Check { get; set; } = RecordCheck.Missing;
}

public sealed class RecordTherapy
{
    [JsonPropertyName("farmaco")]
    public string Drug { get; set; } = "";

    [JsonPropertyName("posologia")]
    public string Dosage { get; set; } = "";

    /// <summary>Un farmaco sospeso sta nell'elenco delle terapie, ma non è una terapia in corso.</summary>
    [JsonPropertyName("sospesa")]
    public bool Suspended { get; set; }

    [JsonPropertyName("verifica")]
    public string Check { get; set; } = RecordCheck.Missing;
}

/// <summary>Una voce che il medico deve guardare prima delle altre.</summary>
public sealed record RecordDoubt(string Section, string Item, string Reason);

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(DocumentRecord))]
internal sealed partial class RecordJsonContext : JsonSerializerContext
{
    /// <summary>Come <see cref="Default"/>, ma con le lettere accentate scritte come sono.</summary>
    public static RecordJsonContext Readable { get; } = new(new JsonSerializerOptions
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });
}
