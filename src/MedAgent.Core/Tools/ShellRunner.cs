using System.Diagnostics;
using System.Globalization;
using System.Text;
using MedAgent.Core.Configuration;
using MedAgent.Core.Diagnostics;

namespace MedAgent.Core.Tools;

/// <summary>Esegue un comando nella shell del sistema (FR-033).</summary>
public sealed class ShellRunner
{
    /// <summary>Un proxy che non esiste: i programmi che rispettano le variabili di proxy non escono dal PC.</summary>
    private const string DeadProxy = "http://127.0.0.1:9";
    private static readonly string[] ProxyVariables = ["HTTPS_PROXY", "HTTP_PROXY", "ALL_PROXY", "https_proxy", "http_proxy", "all_proxy"];

    private readonly ToolOptions _options;

    public ShellRunner(ToolOptions options) => _options = options;

    public async Task<string> RunAsync(string command, string workingDirectory, int? timeoutSeconds, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return "Errore: il comando è vuoto.";
        }

        var onWindows = OperatingSystem.IsWindows();
        if (onWindows && command.AsSpan().Trim().IndexOfAny('\n', '\r') >= 0)
        {
            return "Errore: " + Texts.MultilineCommandOnWindows;
        }

        var start = new ProcessStartInfo
        {
            FileName = onWindows ? "cmd.exe" : "/bin/bash",
            WorkingDirectory = Directory.Exists(workingDirectory) ? workingDirectory : Environment.CurrentDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        if (onWindows)
        {
            // cmd riceve il comando così com'è, dopo /C: nessuna nuova citazione.
            start.Arguments = "/D /C " + command;
        }
        else
        {
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add(command);
        }

        if (!_options.NetworkEnabled)
        {
            foreach (var variable in ProxyVariables)
            {
                start.Environment[variable] = DeadProxy;
            }

            start.Environment["NO_PROXY"] = "127.0.0.1,localhost";
            start.Environment["no_proxy"] = "127.0.0.1,localhost";
        }

        var seconds = timeoutSeconds is > 0 ? timeoutSeconds.Value : _options.ShellTimeoutSeconds;
        using var process = new Process { StartInfo = start };
        var output = new StringBuilder();
        var gate = new Lock();
        void Collect(object sender, DataReceivedEventArgs e)
        {
            if (e.Data is not null)
            {
                lock (gate)
                {
                    // Non si accumula più di quanto potrà mai servire: il doppio del limite, per testa e coda.
                    if (output.Length < _options.MaxOutputChars * 4)
                    {
                        output.AppendLine(e.Data);
                    }
                }
            }
        }

        process.OutputDataReceived += Collect;
        process.ErrorDataReceived += Collect;
        try
        {
            process.Start();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return "Errore: la shell non si avvia.";
        }

        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        var timedOut = false;
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            // Annullamento o tempo scaduto: si chiude il comando con tutti i suoi figli (FR-012).
            Kill(process);
            cancellationToken.ThrowIfCancellationRequested();
            timedOut = true;
        }

        string text;
        lock (gate)
        {
            text = output.ToString();
        }

        var result = new StringBuilder(ToolOutput.Prepare(text, _options.MaxOutputChars));
        if (timedOut)
        {
            result.AppendLine().Append(CultureInfo.InvariantCulture, $"Il comando è stato fermato dopo {seconds} secondi.");
        }
        else if (process.ExitCode != 0)
        {
            result.AppendLine().Append(CultureInfo.InvariantCulture, $"Il comando è terminato con codice {process.ExitCode}.");
        }

        return result.ToString();
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit(2000);
        }
        catch (InvalidOperationException)
        {
            // Già terminato.
        }
    }
}
