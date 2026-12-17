using System.Diagnostics;
using System.Text;
using MedAgent.Core.Configuration;

namespace MedAgent.Core.Tools;

/// <summary>Legge il testo di un documento (FR-030).</summary>
public interface IDocumentReader
{
    /// <summary>Il testo del documento. Se non si riesce a leggerlo: <see cref="DocumentReadException"/>.</summary>
    Task<string> ReadAsync(string path, CancellationToken cancellationToken = default);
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
/// legge da sé i file di testo.
/// </summary>
public sealed class ProcessDocumentReader : IDocumentReader
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);
    private static readonly string[] PlainTextExtensions = [".txt", ".md", ".csv", ".log", ".json", ".xml", ".yaml", ".yml"];

    private readonly string _command;

    public ProcessDocumentReader(ToolOptions options, AppPaths paths)
    {
        _command = !string.IsNullOrWhiteSpace(options.DocumentReaderCommand)
            ? options.DocumentReaderCommand
            : Path.Combine(paths.ToolsDirectory, OperatingSystem.IsWindows() ? "leggi.cmd" : "leggi");
    }

    public async Task<string> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path))
        {
            throw new DocumentReadException($"File non trovato: {path}");
        }

        if (!File.Exists(_command))
        {
            return await ReadPlainTextAsync(path, cancellationToken);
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
            if (process.ExitCode != 0)
            {
                var detail = (await error).Trim();
                throw new DocumentReadException(detail.Length > 0 ? detail : text.Trim().Length > 0 ? text.Trim() : "Il documento non si è potuto leggere.");
            }

            return text;
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            cancellationToken.ThrowIfCancellationRequested();
            throw new DocumentReadException("La lettura del documento ha richiesto troppo tempo.");
        }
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
