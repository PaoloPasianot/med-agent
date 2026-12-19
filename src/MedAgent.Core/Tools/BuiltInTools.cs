using System.ComponentModel;
using System.Globalization;
using System.Text;
using MedAgent.Core.Configuration;
using MedAgent.Core.Permissions;
using Microsoft.Extensions.AI;

namespace MedAgent.Core.Tools;

/// <summary>
/// Gli strumenti di base dell'agente (FR-030 … FR-035). Sono pochi e con descrizioni corte: ogni
/// strumento allunga il prompt che il modello deve leggere (costituzione, principio VI).
/// </summary>
public sealed class BuiltInTools
{
    public const string ReadDocument = "read_document";
    public const string ListDirectory = "list_directory";
    public const string WriteFile = "write_file";
    public const string Shell = "shell";

    /// <summary>I nomi di tutti gli strumenti di base, in ordine.</summary>
    public static IReadOnlyList<string> Names { get; } = [ListDirectory, ReadDocument, Shell, WriteFile];

    private const int MaxDirectoryEntries = 200;

    private readonly ToolOptions _options;
    private readonly IDocumentReader _reader;
    private readonly ShellRunner _shell;
    private readonly Func<string> _workingDirectory;

    public BuiltInTools(ToolOptions options, IDocumentReader reader, Func<string> workingDirectory)
    {
        _options = options;
        _reader = reader;
        _shell = new ShellRunner(options);
        _workingDirectory = workingDirectory;
    }

    /// <summary>Gli strumenti accesi nella configurazione, in ordine di nome.</summary>
    public IReadOnlyList<AIFunction> Create()
    {
        var all = new Dictionary<string, AIFunction>(StringComparer.Ordinal)
        {
            [ReadDocument] = AIFunctionFactory.Create(ReadDocumentAsync, Options(ReadDocument,
                "Legge il testo di un documento (PDF, Word, immagini, testo) dato il percorso.", ToolRisk.ReadOnly)),
            [ListDirectory] = AIFunctionFactory.Create(ListDirectoryContents, Options(ListDirectory,
                "Elenca file e cartelle di una cartella.", ToolRisk.ReadOnly)),
            [WriteFile] = AIFunctionFactory.Create(WriteFileAsync, Options(WriteFile,
                "Scrive un file di testo, sostituendolo se esiste.", ToolRisk.Write)),
            [Shell] = AIFunctionFactory.Create(RunShellAsync, Options(Shell,
                OperatingSystem.IsWindows()
                    ? "Esegue un comando in cmd.exe, su una riga sola."
                    : "Esegue un comando in bash.",
                ToolRisk.Unrestricted)),
        };
        return [.. all.Where(t => !_options.Disabled.Contains(t.Key, StringComparer.OrdinalIgnoreCase))
            .OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => t.Value)];
    }

    /// <summary>Il percorso completo a cui uno strumento si riferisce, come lo vedrà il medico nella conferma.</summary>
    public string ResolvePath(string path)
    {
        var expanded = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
        if (expanded.StartsWith('~'))
        {
            expanded = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + expanded[1..];
        }

        return Path.GetFullPath(expanded, _workingDirectory());
    }

    private static AIFunctionFactoryOptions Options(string name, string description, ToolRisk risk) => new()
    {
        Name = name,
        Description = description,
        AdditionalProperties = ToolMetadata.ForRisk(risk),
        ExcludeResultSchema = true,
    };

    private async Task<string> ReadDocumentAsync(
        [Description("Percorso del file")] string path, CancellationToken cancellationToken)
    {
        try
        {
            // Le note del lettore (per esempio: testo ottenuto con l'OCR) servono anche al modello.
            var document = await _reader.ReadDocumentAsync(ResolvePath(path), cancellationToken);
            var notes = string.Concat(document.Notes.Select(note => $"Nota del lettore: {note}\n"));
            return notes + ToolOutput.Prepare(document.Text, _options.MaxOutputChars);
        }
        catch (DocumentReadException e)
        {
            return "Errore: " + e.Message;
        }
    }

    private string ListDirectoryContents([Description("Percorso della cartella")] string path)
    {
        var directory = new DirectoryInfo(ResolvePath(path));
        if (!directory.Exists)
        {
            return $"Errore: cartella non trovata: {directory.FullName}";
        }

        try
        {
            var entries = directory.EnumerateFileSystemInfos()
                .OrderBy(e => e is FileInfo).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            var text = new StringBuilder().Append(directory.FullName).AppendLine(":");
            foreach (var entry in entries.Take(MaxDirectoryEntries))
            {
                var size = entry is FileInfo file ? FormatSize(file.Length) : "cartella";
                text.Append(CultureInfo.InvariantCulture, $"{entry.Name}  ({size}, {entry.LastWriteTime:dd/MM/yyyy})").AppendLine();
            }

            if (entries.Count > MaxDirectoryEntries)
            {
                text.Append(CultureInfo.InvariantCulture, $"[… altre {entries.Count - MaxDirectoryEntries} voci]").AppendLine();
            }

            return entries.Count == 0 ? $"{directory.FullName}: cartella vuota" : text.ToString().TrimEnd();
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            return $"Errore: la cartella non si può leggere: {directory.FullName}";
        }
    }

    private async Task<string> WriteFileAsync(
        [Description("Percorso del file")] string path,
        [Description("Testo da scrivere")] string content,
        CancellationToken cancellationToken)
    {
        var file = ResolvePath(path);
        try
        {
            var existed = File.Exists(file);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken);
            var lines = content.Length == 0 ? 0 : content.AsSpan().Count('\n') + 1;
            return string.Create(CultureInfo.InvariantCulture, $"{(existed ? "Sostituito" : "Creato")} {file} ({lines} righe).");
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or NotSupportedException)
        {
            return $"Errore: il file non si può scrivere: {file}";
        }
    }

    private Task<string> RunShellAsync(
        [Description("Il comando")] string command,
        [Description("Secondi al massimo (facoltativo)")] int? timeout_secs = null,
        CancellationToken cancellationToken = default) =>
        _shell.RunAsync(command, _workingDirectory(), timeout_secs, cancellationToken);

    private static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes} B"),
        < 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0.#} KB"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024):0.#} MB"),
    };
}
