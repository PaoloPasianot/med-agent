using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using MedAgent.Core.Configuration;
using MedAgent.Core.Sessions;

namespace MedAgent.Core.Works;

/// <summary>Tutto quello che c'è nel file dei lavori.</summary>
internal sealed record WorkFile(IReadOnlyList<Work> Works, IReadOnlyList<WorkRun> Runs);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(WorkFile))]
internal sealed partial class WorkJsonContext : JsonSerializerContext;

/// <summary>
/// I lavori e le loro esecuzioni sul disco, in un file solo cifrato come le sessioni (FR-308): la
/// richiesta e il resoconto possono contenere dati dei pazienti.
/// </summary>
public sealed class WorkStore
{
    private readonly AppPaths _paths;
    private readonly ISessionProtector _protector;

    public WorkStore(AppPaths paths, ISessionProtector protector)
    {
        _paths = paths;
        _protector = protector;
    }

    internal WorkFile Load()
    {
        if (!File.Exists(_paths.WorksFile))
        {
            return new WorkFile([], []);
        }

        try
        {
            var json = _protector.Unprotect(File.ReadAllBytes(_paths.WorksFile));
            var file = JsonSerializer.Deserialize(json, WorkJsonContext.Default.WorkFile);
            return new WorkFile(file?.Works ?? [], file?.Runs ?? []);
        }
        catch (Exception e) when (e is JsonException or CryptographicException)
        {
            // Si mette da parte e si riparte senza lavori: nessuno parte per errore (NFR-4).
            File.Move(_paths.WorksFile, _paths.WorksFile + ".illeggibile", overwrite: true);
            return new WorkFile([], []);
        }
    }

    internal void Save(WorkFile file)
    {
        _paths.EnsureDataDirectory();
        Directory.CreateDirectory(_paths.WorksDirectory);
        var temporary = _paths.WorksFile + ".tmp";
        File.WriteAllBytes(temporary, _protector.Protect(JsonSerializer.SerializeToUtf8Bytes(file, WorkJsonContext.Default.WorkFile)));
        File.Move(temporary, _paths.WorksFile, overwrite: true);
    }
}
