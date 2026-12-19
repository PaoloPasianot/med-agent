using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MedAgent.Core.Configuration;
using MedAgent.Core.Diagnostics;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MedAgent.Core.Sessions;

/// <summary>I dati di una conversazione salvata, senza il contenuto.</summary>
public sealed record SessionInfo(
    string Id, string Title, DateTimeOffset Created, DateTimeOffset Updated, string WorkingDirectory, int ContextTokens);

/// <summary>Una conversazione salvata: i suoi dati e lo stato dell'agente serializzato.</summary>
public sealed record SessionRecord(SessionInfo Info, string StateJson);

/// <summary>Le conversazioni salvate (FR-050 … FR-053).</summary>
public interface ISessionStore
{
    Task SaveAsync(SessionRecord record, CancellationToken cancellationToken = default);

    /// <summary>Dalla più recente.</summary>
    Task<IReadOnlyList<SessionInfo>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>Le conversazioni che contengono tutte le parole, nel titolo o nei messaggi (FR-206).</summary>
    Task<IReadOnlyList<SessionInfo>> SearchAsync(string query, CancellationToken cancellationToken = default);

    Task<SessionRecord?> LoadAsync(string id, CancellationToken cancellationToken = default);

    Task RenameAsync(string id, string title, CancellationToken cancellationToken = default);

    Task DeleteAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>Elimina tutte le conversazioni e lo stato del prompt salvato dal motore (FR-052).</summary>
    Task DeleteAllAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// SQLite in un file locale. <c>secure_delete</c> sovrascrive le pagine liberate e dopo ogni
/// cancellazione il file viene ricompattato: il contenuto cancellato non resta nel file.
/// </summary>
public sealed class SessionStore : ISessionStore
{
    private const string Schema = """
        CREATE TABLE IF NOT EXISTS sessioni (
            id TEXT PRIMARY KEY,
            titolo TEXT NOT NULL,
            creata TEXT NOT NULL,
            aggiornata TEXT NOT NULL,
            cartella TEXT NOT NULL,
            token_contesto INTEGER NOT NULL DEFAULT 0,
            stato BLOB NOT NULL
        );
        """;

    private readonly AppPaths _paths;
    private readonly ISessionProtector _protector;
    private readonly ILogger _logger;
    private readonly string _connectionString;
    private bool _initialized;

    public SessionStore(AppPaths paths, ISessionProtector? protector = null, ILogger<SessionStore>? logger = null)
    {
        _paths = paths;
        _protector = protector ?? new SessionProtector();
        _logger = logger ?? NullLogger<SessionStore>.Instance;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = paths.SessionsDatabase,
            // Senza pool la connessione si chiude davvero e il file si può cancellare o copiare.
            Pooling = false,
        }.ToString();
    }

    /// <summary>Un identificatore che si ordina per data: <c>AAAAMMGG-HHMMSS-xxxx</c>.</summary>
    public static string NewId(DateTimeOffset now) =>
        string.Create(CultureInfo.InvariantCulture, $"{now.LocalDateTime:yyyyMMdd-HHmmss}-{RandomNumberGenerator.GetHexString(4, lowercase: true)}");

    public async Task SaveAsync(SessionRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO sessioni (id, titolo, creata, aggiornata, cartella, token_contesto, stato)
            VALUES ($id, $titolo, $creata, $aggiornata, $cartella, $token, $stato)
            ON CONFLICT(id) DO UPDATE SET
                titolo = excluded.titolo, aggiornata = excluded.aggiornata, cartella = excluded.cartella,
                token_contesto = excluded.token_contesto, stato = excluded.stato;
            """;
        command.Parameters.AddWithValue("$id", record.Info.Id);
        command.Parameters.AddWithValue("$titolo", record.Info.Title);
        command.Parameters.AddWithValue("$creata", record.Info.Created.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$aggiornata", record.Info.Updated.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$cartella", record.Info.WorkingDirectory);
        command.Parameters.AddWithValue("$token", record.Info.ContextTokens);
        command.Parameters.AddWithValue("$stato", _protector.Protect(Encoding.UTF8.GetBytes(record.StateJson)));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SessionInfo>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, titolo, creata, aggiornata, cartella, token_contesto FROM sessioni ORDER BY aggiornata DESC, id DESC;";
        var sessions = new List<SessionInfo>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            sessions.Add(ReadInfo(reader));
        }

        return sessions;
    }

    public async Task<IReadOnlyList<SessionInfo>> SearchAsync(string query, CancellationToken cancellationToken = default)
    {
        var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0)
        {
            return await ListAsync(cancellationToken);
        }

        // Il contenuto è cifrato: non lo può cercare il database, lo si legge una conversazione alla volta.
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, titolo, creata, aggiornata, cartella, token_contesto, stato FROM sessioni ORDER BY aggiornata DESC, id DESC;";
        var matches = new List<SessionInfo>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var info = ReadInfo(reader);
            string text;
            try
            {
                text = info.Title + "\n" + SessionText.Extract(Encoding.UTF8.GetString(_protector.Unprotect((byte[])reader[6])));
            }
            catch (Exception e) when (e is CryptographicException or System.Text.Json.JsonException)
            {
                // Una conversazione che non si riesce a leggere non ferma la ricerca.
                text = info.Title;
            }

            if (words.All(word => text.Contains(word, StringComparison.CurrentCultureIgnoreCase)))
            {
                matches.Add(info);
            }
        }

        return matches;
    }

    public async Task<SessionRecord?> LoadAsync(string id, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, titolo, creata, aggiornata, cartella, token_contesto, stato FROM sessioni WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var state = Encoding.UTF8.GetString(_protector.Unprotect((byte[])reader[6]));
        return new SessionRecord(ReadInfo(reader), state);
    }

    public async Task RenameAsync(string id, string title, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE sessioni SET titolo = $titolo WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$titolo", title.Trim());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await ExecuteAsync(connection, "DELETE FROM sessioni WHERE id = $id;", cancellationToken, ("$id", id));
        await ExecuteAsync(connection, "VACUUM;", cancellationToken);
        Log.SessionOperation(_logger, id, "cancellata");
    }

    public async Task DeleteAllAsync(CancellationToken cancellationToken = default)
    {
        await using (var connection = await OpenAsync(cancellationToken))
        {
            await ExecuteAsync(connection, "DELETE FROM sessioni;", cancellationToken);
            await ExecuteAsync(connection, "VACUUM;", cancellationToken);
        }

        if (Directory.Exists(_paths.EngineCacheDirectory))
        {
            foreach (var file in Directory.EnumerateFiles(_paths.EngineCacheDirectory, "*.g4kv*"))
            {
                File.Delete(file);
            }
        }

        Log.SessionOperation(_logger, "*", "cancellate tutte");
    }

    private static SessionInfo ReadInfo(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        DateTimeOffset.Parse(reader.GetString(3), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        reader.GetString(4),
        reader.GetInt32(5));

    private static async Task ExecuteAsync(
        SqliteConnection connection, string sql, CancellationToken cancellationToken, params (string Name, object Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        _paths.EnsureDataDirectory();
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        // Il giornale in modalità DELETE non lascia accanto al file una copia delle pagine (come farebbe il WAL).
        await ExecuteAsync(connection, "PRAGMA journal_mode = DELETE; PRAGMA secure_delete = ON;", cancellationToken);
        if (!_initialized)
        {
            await ExecuteAsync(connection, Schema, cancellationToken);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(_paths.SessionsDatabase, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            _initialized = true;
        }

        return connection;
    }
}
