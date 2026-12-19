using System.Text.Json;
using MedAgent.Core.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MedAgent.Core.Permissions;

/// <summary>
/// Le scelte "Consenti sempre" e "Mai" del medico, per nome di strumento, in un file dell'utente
/// (FR-023). La scrittura è atomica; un file illeggibile viene messo da parte.
/// </summary>
public sealed class PermissionStore
{
    private readonly string _file;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private readonly SortedSet<string> _always = new(StringComparer.Ordinal);
    private readonly SortedSet<string> _never = new(StringComparer.Ordinal);

    public PermissionStore(string file, ILogger<PermissionStore>? logger = null)
    {
        _file = file;
        _logger = logger ?? NullLogger<PermissionStore>.Instance;
        Load();
    }

    public IReadOnlyList<string> AlwaysAllowed
    {
        get
        {
            lock (_gate)
            {
                return [.. _always];
            }
        }
    }

    public IReadOnlyList<string> NeverAllowed
    {
        get
        {
            lock (_gate)
            {
                return [.. _never];
            }
        }
    }

    public bool IsAlwaysAllowed(string toolName)
    {
        lock (_gate)
        {
            return _always.Contains(toolName) && !_never.Contains(toolName);
        }
    }

    public bool IsNeverAllowed(string toolName)
    {
        lock (_gate)
        {
            return _never.Contains(toolName);
        }
    }

    public void AlwaysAllow(string toolName) => Change(() =>
    {
        _never.Remove(toolName);
        _always.Add(toolName);
    });

    public void NeverAllow(string toolName) => Change(() =>
    {
        _always.Remove(toolName);
        _never.Add(toolName);
    });

    /// <summary>Dimentica la regola per uno strumento.</summary>
    public void Forget(string toolName) => Change(() =>
    {
        _always.Remove(toolName);
        _never.Remove(toolName);
    });

    private void Load()
    {
        if (!File.Exists(_file))
        {
            return;
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(_file));
            Read(document.RootElement, "always", _always);
            Read(document.RootElement, "never", _never);
        }
        catch (Exception e) when (e is JsonException or IOException or InvalidOperationException)
        {
            // Si riparte senza regole: l'agente chiederà tutto di nuovo (NFR-4).
            var backup = _file + ".illeggibile";
            try
            {
                File.Move(_file, backup, overwrite: true);
            }
            catch (IOException)
            {
                // Resta dov'è: verrà sovrascritto alla prossima scelta.
            }

            _always.Clear();
            _never.Clear();
            Log.PermissionsCorrupted(_logger, Path.GetFileName(backup));
        }
    }

    private static void Read(JsonElement root, string name, SortedSet<string> target)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Il file dei permessi non è un oggetto.");
        }

        if (root.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in list.EnumerateArray())
            {
                if (item.GetString() is { Length: > 0 } tool)
                {
                    target.Add(tool);
                }
            }
        }
    }

    private void Change(Action change)
    {
        lock (_gate)
        {
            change();
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var temporary = _file + ".tmp";
            using (var stream = File.Create(temporary))
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartObject();
                Write(writer, "always", _always);
                Write(writer, "never", _never);
                writer.WriteEndObject();
            }

            File.Move(temporary, _file, overwrite: true);
        }
    }

    private static void Write(Utf8JsonWriter writer, string name, SortedSet<string> values)
    {
        writer.WriteStartArray(name);
        foreach (var value in values)
        {
            writer.WriteStringValue(value);
        }

        writer.WriteEndArray();
    }
}
