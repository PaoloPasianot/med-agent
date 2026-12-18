using System.Text;
using MedAgent.Core.Configuration;
using MedAgent.Core.Tools;
using Microsoft.Extensions.AI;

namespace MedAgent.Core.Records;

/// <summary>Una scheda appena estratta, con il testo del documento su cui è stata controllata.</summary>
public sealed record ExtractedRecord(DocumentRecord Record, string Text);

/// <summary>Dal file di un documento alla sua scheda (FR-240).</summary>
public interface IRecordExtractor
{
    /// <summary>
    /// Legge il documento, lo fa trascrivere al modello e controlla ogni voce sul testo.
    /// <paramref name="onLines"/> riceve il numero di righe trascritte finora.
    /// Un documento illeggibile dà <see cref="DocumentReadException"/>, un problema del modello
    /// <see cref="Models.ModelException"/>.
    /// </summary>
    Task<ExtractedRecord> ExtractAsync(string path, Action<int>? onLines = null, CancellationToken cancellationToken = default);
}

/// <summary>
/// Il modello trascrive il documento un pezzo alla volta (compiti/scheda.md), a temperatura zero;
/// poi, senza modello, <see cref="RecordBuilder"/> ricerca ogni voce nel testo. Stesse richieste e
/// stessi limiti di <c>pacchetto/estrai</c>.
/// </summary>
public sealed class RecordExtractor : IRecordExtractor
{
    public const int MaxOutputTokens = 2500;
    public const int MaxCharsPerRequest = 7000;
    public const string TruncatedNote = "una risposta del modello si è fermata al limite di token: alcune voci possono mancare";

    private const string Placeholder = "{{ testo }}";
    private const int MaxSplitLevel = 3;
    private const int MinCharsToSplit = 1500;

    private readonly IChatClient _client;
    private readonly IDocumentReader _reader;
    private readonly AppPaths _paths;
    private readonly TimeProvider _time;
    private readonly Func<string?>? _recordsModel;

    public RecordExtractor(
        IChatClient client, IDocumentReader reader, AppPaths paths, TimeProvider? timeProvider = null, Func<string?>? recordsModel = null)
    {
        _recordsModel = recordsModel;
        _client = client;
        _reader = reader;
        _paths = paths;
        _time = timeProvider ?? TimeProvider.System;
    }

    public async Task<ExtractedRecord> ExtractAsync(string path, Action<int>? onLines = null, CancellationToken cancellationToken = default)
    {
        var document = await _reader.ReadDocumentAsync(path, cancellationToken);
        var task = Prompt("scheda.md", mustContain: Placeholder);
        var system = Prompt("scheda-sistema.md", mustContain: null).Trim();
        var lines = 0;

        async Task<(string Response, bool Truncated)> AskAsync(string piece, CancellationToken token)
        {
            var messages = new List<ChatMessage>();
            if (system.Length > 0)
            {
                messages.Add(new ChatMessage(ChatRole.System, system));
            }

            messages.Add(new ChatMessage(ChatRole.User, task.Replace(Placeholder, piece, StringComparison.Ordinal)));
            // Le schede le trascrive sempre il modello veloce, anche se per la chat il medico ha scelto il clinico.
            var options = new ChatOptions
            {
                MaxOutputTokens = MaxOutputTokens,
                Temperature = 0f,
                ModelId = string.IsNullOrWhiteSpace(_recordsModel?.Invoke()) ? null : _recordsModel!.Invoke(),
            };
            var response = new StringBuilder();
            ChatFinishReason? finish = null;
            await foreach (var update in _client.GetStreamingResponseAsync(messages, options, token))
            {
                finish = update.FinishReason ?? finish;
                foreach (var content in update.Contents.OfType<TextContent>())
                {
                    response.Append(content.Text);
                    lines += content.Text.AsSpan().Count('\n');
                    onLines?.Invoke(lines);
                }
            }

            return (response.ToString(), finish == ChatFinishReason.Length);
        }

        var (voices, truncated) = await TranscribeAsync(document.Text, AskAsync, MaxCharsPerRequest, cancellationToken);
        var notes = document.Notes.ToList();
        if (truncated)
        {
            notes.Add(TruncatedNote);
        }

        var today = DateOnly.FromDateTime(_time.GetLocalNow().DateTime);
        var record = RecordBuilder.Compose(voices, document.Text, document.Format, notes, document.Ocr, today);
        record.Document.File = Path.GetFileName(path);
        return new ExtractedRecord(record, document.Text);
    }

    /// <summary>
    /// Le voci di un documento, fatto trascrivere un pezzo alla volta. Se una risposta si ferma al
    /// limite di token il pezzo si divide in due e si riprova: meglio più lento che perdere delle
    /// righe. <c>Truncated</c> è vero se una risposta è rimasta a metà anche dopo le divisioni.
    /// </summary>
    internal static async Task<(Transcription Voices, bool Truncated)> TranscribeAsync(
        string text,
        Func<string, CancellationToken, Task<(string Response, bool Truncated)>> ask,
        int maxChars,
        CancellationToken cancellationToken)
    {
        var parts = new List<Transcription>();
        var truncated = false;

        async Task PieceAsync(string piece, int level)
        {
            var (response, stopped) = await ask(piece, cancellationToken);
            if (stopped && level < MaxSplitLevel && piece.Length > MinCharsToSplit)
            {
                var halves = TranscriptionParser.Split(piece, (piece.Length / 2) + 200);
                if (halves.Count > 1)
                {
                    foreach (var half in halves)
                    {
                        await PieceAsync(half, level + 1);
                    }

                    return;
                }
            }

            truncated |= stopped;
            parts.Add(TranscriptionParser.Parse(response));
        }

        foreach (var piece in TranscriptionParser.Split(TranscriptionParser.ForModel(text), maxChars))
        {
            await PieceAsync(piece, 0);
        }

        return (TranscriptionParser.Merge(parts), truncated);
    }

    /// <summary>
    /// Il testo di un compito: quello nella cartella di MedAgent (il medico può averlo ritoccato),
    /// se c'è e contiene quel che deve; altrimenti quello incluso nel programma.
    /// </summary>
    private string Prompt(string name, string? mustContain)
    {
        var file = Path.Combine(_paths.TasksDirectory, name);
        try
        {
            if (File.Exists(file))
            {
                var text = File.ReadAllText(file);
                if (mustContain is null || text.Contains(mustContain, StringComparison.Ordinal))
                {
                    return text;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Si usa quello incluso.
        }

        return BuiltInPrompt(name);
    }

    internal static string BuiltInPrompt(string name)
    {
        using var stream = typeof(RecordExtractor).Assembly.GetManifestResourceStream("MedAgent.Core.Compiti." + name)
            ?? throw new InvalidOperationException($"Manca il compito incluso: {name}");
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
}
