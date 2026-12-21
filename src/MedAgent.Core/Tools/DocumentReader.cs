using System.Diagnostics;
using System.Text;
using MedAgent.Core.Configuration;

namespace MedAgent.Core.Tools;

/// <summary>
/// Un documento letto: il testo, da che tipo di file viene, quello che il lettore ha da dire (per
/// esempio che la firma non è stata verificata) e se il testo viene dall'OCR, cioè da una scansione
/// o da una foto: in quel caso i numeri vanno confrontati con l'originale.
/// </summary>
public sealed record DocumentContent(string Text, string Format, IReadOnlyList<string> Notes, bool Ocr);

/// <summary>Legge il testo di un documento (FR-030).</summary>
public interface IDocumentReader
{
    /// <summary>Il documento con le note del lettore. Se non si riesce a leggerlo: <see cref="DocumentReadException"/>.</summary>
    Task<DocumentContent> ReadDocumentAsync(string path, CancellationToken cancellationToken = default);

    /// <summary>Solo il testo del documento.</summary>
    async Task<string> ReadAsync(string path, CancellationToken cancellationToken = default) =>
        (await ReadDocumentAsync(path, cancellationToken)).Text;
}

/// <summary>Un documento che non si è potuto leggere; il messaggio è per il medico e per il modello.</summary>
public sealed class DocumentReadException : Exception
{
    public DocumentReadException()
    {
    }

    public DocumentReadException(string message)
        : base(message)
    {
    }

    public DocumentReadException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Usa il lettore di MedAgent (<c>strumenti/leggi</c>, cioè <c>leggi.py</c>) come processo: PDF anche
/// scansionati, Word, RTF, ODT, pagine web, immagini, file firmati. Se il lettore non è installato
/// legge da sé i file di testo. Le note del lettore arrivano sul suo canale degli errori, una per
/// riga, precedute da "Nota:"; il formato si deduce dal nome del file.
/// </summary>
public sealed class ProcessDocumentReader : IDocumentReader
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);
    private const string NotePrefix = "Nota:";
    private const string OcrNote = "testo ottenuto con l'OCR";
    private static readonly string[] PlainTextExtensions = [".txt", ".md", ".csv", ".log", ".json", ".xml", ".yaml", ".yml"];
    private static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png", ".tif", ".tiff", ".bmp", ".gif", ".webp"];

    private readonly string _command;
    private readonly string[] _arguments = [];

    public ProcessDocumentReader(ToolOptions options, AppPaths paths)
    {
        var script = Path.Combine(paths.ToolsDirectory, "leggi.py");
        if (!string.IsNullOrWhiteSpace(options.DocumentReaderCommand))
        {
            _command = options.DocumentReaderCommand;
        }
        else if (File.Exists(script) && File.Exists(options.Python))
        {
            // Direttamente, senza leggi.cmd: quello cerca Python in MEDAGENT_PY, che c'è solo se MedAgent parte
            // dal comando medagent; e cmd.exe leggerebbe come comandi certi caratteri del nome di un documento.
            _command = options.Python;
            _arguments = ["-X", "utf8", "-I", script];
        }
        else
        {
            _command = Path.Combine(paths.ToolsDirectory, OperatingSystem.IsWindows() ? "leggi.cmd" : "leggi");
        }
    }

    public async Task<DocumentContent> ReadDocumentAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path))
        {
            throw new DocumentReadException($"File non trovato: {path}");
        }

        if (!File.Exists(_command))
        {
            return new DocumentContent(await ReadPlainTextAsync(path, cancellationToken), "testo", [], Ocr: false);
        }

        var start = new ProcessStartInfo(_command)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in _arguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.ArgumentList.Add(path);
        start.Environment["PYTHONIOENCODING"] = "utf-8";

        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new DocumentReadException("Il lettore dei documenti non si avvia.", e);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            var text = await output;
            var standardError = await error;
            var notes = Notes(standardError);
            if (process.ExitCode != 0)
            {
                throw new DocumentReadException(Failure(standardError, text));
            }

            var ocr = notes.Any(n => n.StartsWith(OcrNote, StringComparison.OrdinalIgnoreCase));
            return new DocumentContent(text, Format(path, ocr), notes, ocr);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            cancellationToken.ThrowIfCancellationRequested();
            throw new DocumentReadException("La lettura del documento ha richiesto troppo tempo.");
        }
    }

    /// <summary>Le righe "Nota: ..." del lettore; il resto del suo canale degli errori non interessa.</summary>
    internal static IReadOnlyList<string> Notes(string standardError) =>
        [.. standardError.Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.StartsWith(NotePrefix, StringComparison.Ordinal))
            .Select(line => line[NotePrefix.Length..].Trim())
            .Where(line => line.Length > 0)];

    /// <summary>Perché il lettore non ha letto: lo dice sul canale degli errori o, come leggi.py, in uscita.</summary>
    private static string Failure(string standardError, string output)
    {
        var detail = string.Join('\n', standardError.Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith(NotePrefix, StringComparison.Ordinal)));
        if (detail.Length == 0)
        {
            detail = output.Trim();
        }

        if (detail.StartsWith("Errore:", StringComparison.Ordinal))
        {
            detail = detail["Errore:".Length..].Trim();
        }

        return detail.Length > 0 ? detail : "Il documento non si è potuto leggere.";
    }

    /// <summary>Il formato da mostrare nella scheda. È un'indicazione per il medico, non decide niente.</summary>
    internal static string Format(string path, bool ocr)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension == ".p7m")
        {
            extension = Path.GetExtension(Path.GetFileNameWithoutExtension(path)).ToLowerInvariant();
        }

        return extension switch
        {
            ".pdf" => ocr ? "pdf scansionato" : "pdf",
            _ when ImageExtensions.Contains(extension) || ocr => "immagine",
            ".htm" or ".html" => "html",
            ".txt" or ".md" or ".csv" or ".log" or "" => "testo",
            _ => extension[1..],
        };
    }

    private static async Task<string> ReadPlainTextAsync(string path, CancellationToken cancellationToken)
    {
        if (!PlainTextExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
        {
            throw new DocumentReadException(
                "Il lettore dei documenti di MedAgent non è installato: senza, si leggono solo i file di testo.");
        }

        return await File.ReadAllTextAsync(path, cancellationToken);
    }
}
