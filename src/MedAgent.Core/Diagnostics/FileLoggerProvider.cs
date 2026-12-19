using System.Globalization;
using Microsoft.Extensions.Logging;

namespace MedAgent.Core.Diagnostics;

/// <summary>
/// Scrive i log in un file al giorno dentro la cartella <c>log</c> e cancella quelli più vecchi di
/// 14 giorni (FR-082).
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    public const int RetentionDays = 14;
    private const string Prefix = "agente-";

    private readonly string _directory;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();

    public FileLoggerProvider(string directory, TimeProvider? timeProvider = null)
    {
        _directory = directory;
        _time = timeProvider ?? TimeProvider.System;
        Directory.CreateDirectory(directory);
        DeleteOldFiles();
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    public void Dispose()
    {
    }

    private void DeleteOldFiles()
    {
        var limit = _time.GetLocalNow().Date.AddDays(-RetentionDays);
        foreach (var file in Directory.EnumerateFiles(_directory, Prefix + "*.log"))
        {
            var stamp = Path.GetFileNameWithoutExtension(file)[Prefix.Length..];
            if (DateTime.TryParseExact(stamp, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                && day < limit)
            {
                try
                {
                    File.Delete(file);
                }
                catch (IOException)
                {
                    // Lo riproveremo al prossimo avvio.
                }
            }
        }
    }

    private void Write(string category, LogLevel level, string message, Exception? exception)
    {
        var now = _time.GetLocalNow();
        var file = Path.Combine(_directory, Prefix + now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log");
        // Dell'eccezione si registra solo il tipo: il messaggio può contenere percorsi o testo.
        var line = string.Create(CultureInfo.InvariantCulture,
            $"{now:HH:mm:ss} {level,-11} {category}: {message}{(exception is null ? "" : " [" + exception.GetType().Name + "]")}{Environment.NewLine}");
        lock (_gate)
        {
            try
            {
                File.AppendAllText(file, line);
            }
            catch (IOException)
            {
                // Il log non deve mai fermare l'agente.
            }
        }
    }

    private sealed class FileLogger(FileLoggerProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                provider.Write(category, logLevel, formatter(state, exception), exception);
            }
        }
    }
}
