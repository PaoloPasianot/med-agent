using System.Diagnostics;
using System.Globalization;
using MedAgent.Core.Configuration;
using MedAgent.Core.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MedAgent.Core.Models;

/// <summary>Stato, avvio e arresto del motore locale (FR-083).</summary>
public interface IModelHost
{
    /// <summary>Vero se l'agente sa come avviare il motore.</summary>
    bool CanStart { get; }

    Task<bool> IsReadyAsync(CancellationToken cancellationToken = default);

    /// <summary>Avvia il motore, se non è già acceso, e aspetta che risponda.</summary>
    Task StartAsync(CancellationToken cancellationToken = default);

    Task StopAsync(CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IModelHost"/>
public sealed class ModelHost : IModelHost, IDisposable
{
    private readonly ModelOptions _options;
    private readonly AppPaths _paths;
    private readonly HttpClient _http;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;
    private Process? _process;

    public ModelHost(
        ModelOptions options, AppPaths paths, ILogger<ModelHost>? logger = null, HttpClient? httpClient = null, TimeProvider? timeProvider = null)
    {
        _options = options;
        _paths = paths;
        _logger = logger ?? NullLogger<ModelHost>.Instance;
        _http = httpClient ?? LoopbackGuard.CreateHttpClient(options.Endpoint);
        _time = timeProvider ?? TimeProvider.System;
    }

    public bool CanStart => !string.IsNullOrWhiteSpace(_options.StartCommand);

    /// <summary>Ogni quanto si controlla se il motore è pronto durante l'avvio.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);

    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            using var response = await _http.GetAsync(new Uri(_options.Endpoint, "models"), timeout.Token);
            return response.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (await IsReadyAsync(cancellationToken))
        {
            return;
        }

        if (!CanStart)
        {
            throw new InvalidOperationException("Non so come avviare il modello: manca il comando nella configurazione. Avvialo con \"medagent avvia\".");
        }

        Directory.CreateDirectory(_paths.EngineCacheDirectory);
        Directory.CreateDirectory(_paths.LogDirectory);
        var start = new ProcessStartInfo(_options.StartCommand!)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
        };
        foreach (var argument in _options.StartArguments)
        {
            start.ArgumentList.Add(argument);
        }

        // Il motore salva qui lo stato del prompt di sistema già letto (mai il testo dei messaggi).
        start.Environment["GEMMA4_KV_DIR"] = _paths.EngineCacheDirectory;

        var log = Path.Combine(_paths.LogDirectory, "server.log");
        File.WriteAllText(log, "");
        var process = new Process { StartInfo = start };
        void Append(object sender, DataReceivedEventArgs e)
        {
            if (e.Data is not null)
            {
                try
                {
                    File.AppendAllText(log, e.Data + Environment.NewLine);
                }
                catch (IOException)
                {
                    // Il log del motore non è essenziale.
                }
            }
        }

        process.OutputDataReceived += Append;
        process.ErrorDataReceived += Append;
        process.Start();
        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        _process = process;
        Log.EngineState(_logger, "avviato");

        var deadline = _time.GetUtcNow() + TimeSpan.FromSeconds(_options.StartTimeoutSeconds);
        while (_time.GetUtcNow() < deadline)
        {
            if (await IsReadyAsync(cancellationToken))
            {
                Log.EngineState(_logger, "pronto");
                return;
            }

            if (process.HasExited)
            {
                // Aspetta anche la fine dell'output, così il motivo è nel file di log.
                await process.WaitForExitAsync(cancellationToken);
                Log.EngineState(_logger, "terminato");
                throw new InvalidOperationException($"Il modello non è partito (dettagli in {log}).");
            }

            await Task.Delay(PollInterval, _time, cancellationToken);
        }

        throw new TimeoutException(string.Create(CultureInfo.InvariantCulture,
            $"Il modello non risponde dopo {_options.StartTimeoutSeconds / 60} minuti (dettagli in {log})."));
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (_process is { HasExited: false } process)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(cancellationToken);
        }
        else if (CanStart && _options.StartArguments.Count > 0)
        {
            // Un motore avviato da altri (lo script medagent): si ferma come fa lo script.
            var stop = new ProcessStartInfo(_options.StartCommand!) { UseShellExecute = false, CreateNoWindow = true };
            stop.ArgumentList.Add(_options.StartArguments[0]);
            stop.ArgumentList.Add("stop");
            stop.ArgumentList.Add("--port");
            stop.ArgumentList.Add(_options.Port.ToString(CultureInfo.InvariantCulture));
            using var stopper = Process.Start(stop);
            if (stopper is not null)
            {
                await stopper.WaitForExitAsync(cancellationToken);
            }
        }

        _process?.Dispose();
        _process = null;
        Log.EngineState(_logger, "fermato");
    }

    public void Dispose()
    {
        _process?.Dispose();
        _http.Dispose();
    }
}
