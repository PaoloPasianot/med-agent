using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MedAgent.Core.Configuration;
using MedAgent.Core.Diagnostics;
using MedAgent.Core.Permissions;
using MedAgent.Core.Tools;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace MedAgent.Core.Extensions;

/// <summary>Com'è andato l'avvio di un'estensione.</summary>
public sealed record ExtensionStatus(string Name, bool Started, int ToolCount);

/// <summary>
/// Le estensioni: server MCP avviati come processi locali (FR-070 … FR-073). Si avviano una volta,
/// alla prima conversazione; se una non parte l'agente lavora senza.
/// </summary>
public sealed partial class ExtensionManager : IAsyncDisposable
{
    /// <summary>Variabili che un'estensione non può impostare: cambiano che cosa viene eseguito (FR-072).</summary>
    private static readonly HashSet<string> BlockedVariables = new(StringComparer.OrdinalIgnoreCase)
    {
        "PATH", "PATHEXT", "SystemRoot", "windir", "LD_LIBRARY_PATH", "LD_PRELOAD", "LD_AUDIT", "LD_DEBUG",
        "LD_BIND_NOW", "LD_ASSUME_KERNEL", "DYLD_LIBRARY_PATH", "DYLD_INSERT_LIBRARIES", "DYLD_FRAMEWORK_PATH",
        "PYTHONPATH", "PYTHONHOME", "NODE_OPTIONS", "RUBYOPT", "GEM_PATH", "GEM_HOME", "CLASSPATH", "GO111MODULE",
        "GOROOT", "APPINIT_DLLS", "SESSIONNAME", "ComSpec", "TEMP", "TMP", "LOCALAPPDATA", "USERPROFILE",
        "HOMEDRIVE", "HOMEPATH",
    };

    private readonly IList<ExtensionOptions> _extensions;
    private readonly ToolOptions _toolOptions;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger _logger;
    private readonly List<McpClient> _clients = [];
    private readonly List<AIFunction> _tools = [];
    private readonly Dictionary<string, string> _instructions = new(StringComparer.Ordinal);
    private readonly List<string> _failures = [];
    private readonly List<ExtensionStatus> _status = [];
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _started;
    private bool _restartRequested;

    public ExtensionManager(MedAgentOptions options, ILoggerFactory? loggerFactory = null)
    {
        _extensions = options.Extensions;
        _toolOptions = options.Tools;
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _logger = _loggerFactory.CreateLogger<ExtensionManager>();
    }

    /// <summary>Gli strumenti delle estensioni avviate, con il nome <c>estensione__strumento</c>.</summary>
    public IReadOnlyList<AIFunction> Tools => _tools;

    /// <summary>Le istruzioni che ogni estensione dà al modello, per nome.</summary>
    public IReadOnlyDictionary<string, string> Instructions => _instructions;

    /// <summary>Le estensioni che non sono partite (FR-073).</summary>
    public IReadOnlyList<string> Failures => _failures;

    /// <summary>Com'è andato l'avvio di ogni estensione accesa (FR-220).</summary>
    public IReadOnlyList<ExtensionStatus> Status => _status;

    /// <summary>Le estensioni sono cambiate: alla prossima conversazione si fermano e ripartono (FR-220).</summary>
    public void RequestRestart() => _restartRequested = true;

    /// <summary>Il nome pubblico di uno strumento: prefisso dell'estensione e soli caratteri validi (FR-071).</summary>
    public static string ToolName(string extension, string tool)
    {
        var name = InvalidNameCharacters().Replace(Key(extension) + "__" + tool, "_");
        return name.Length <= 64 ? name : name[..64];
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_restartRequested)
            {
                _restartRequested = false;
                await StopAllAsync();
            }

            if (_started)
            {
                return;
            }

            _started = true;
            foreach (var extension in _extensions.Where(e => e.Enabled))
            {
                try
                {
                    var count = await StartOneAsync(extension, cancellationToken);
                    _status.Add(new ExtensionStatus(extension.Name, true, count));
                }
                catch (Exception e) when (e is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    _failures.Add(extension.Name);
                    _status.Add(new ExtensionStatus(extension.Name, false, 0));
                    Log.ExtensionFailed(_logger, extension.Name, e.GetType().Name);
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAllAsync();
        _gate.Dispose();
    }

    private async Task StopAllAsync()
    {
        foreach (var client in _clients)
        {
            await client.DisposeAsync();
        }

        _clients.Clear();
        _tools.Clear();
        _instructions.Clear();
        _failures.Clear();
        _status.Clear();
        _started = false;
    }

    private static string Key(string extension) => InvalidNameCharacters().Replace(extension.Trim().ToLowerInvariant(), "_");

    [GeneratedRegex("[^A-Za-z0-9_-]")]
    private static partial Regex InvalidNameCharacters();

    private async Task<int> StartOneAsync(ExtensionOptions extension, CancellationToken cancellationToken)
    {
        // Prima di tutto: niente telemetria e, a rete spenta, un proxy che non esiste, come per i
        // comandi (FR-033). Un'estensione è un programma di altri: Windows-MCP, per esempio, per
        // impostazione sua manda dati a un servizio esterno.
        var environment = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["ANONYMIZED_TELEMETRY"] = "false",
            ["DO_NOT_TRACK"] = "1",
        };
        if (!_toolOptions.NetworkEnabled)
        {
            foreach (var proxy in (ReadOnlySpan<string>)["HTTPS_PROXY", "HTTP_PROXY", "ALL_PROXY", "https_proxy", "http_proxy", "all_proxy"])
            {
                environment[proxy] = "http://127.0.0.1:9";
            }

            environment["NO_PROXY"] = "127.0.0.1,localhost";
        }

        foreach (var (name, value) in extension.Environment)
        {
            if (BlockedVariables.Contains(name))
            {
                Log.EnvironmentVariableBlocked(_logger, extension.Name, name);
            }
            else
            {
                environment[name] = value;
            }
        }

        var transport = new StdioClientTransport(
            new StdioClientTransportOptions
            {
                Name = extension.Name,
                Command = extension.Command,
                Arguments = [.. extension.Arguments],
                EnvironmentVariables = environment,
            },
            _loggerFactory);
        var timeout = TimeSpan.FromSeconds(Math.Max(1, extension.TimeoutSeconds));
        var clientOptions = new McpClientOptions
        {
            ClientInfo = new Implementation { Name = "MedAgent", Version = "0.1.0" },
            InitializationTimeout = timeout,
        };
        var client = await McpClient.CreateAsync(transport, clientOptions, _loggerFactory, cancellationToken);
        _clients.Add(client);

        var count = 0;
        foreach (var tool in await client.ListToolsAsync(cancellationToken: cancellationToken))
        {
            if (extension.AvailableTools.Count > 0 && !extension.AvailableTools.Contains(tool.Name, StringComparer.Ordinal))
            {
                continue;
            }

            // Senza dichiarazione di sola lettura uno strumento è una modifica (FR-021).
            var risk = tool.ProtocolTool.Annotations?.ReadOnlyHint == true ? ToolRisk.ReadOnly
                : extension.AlwaysAsk ? ToolRisk.Unrestricted
                : ToolRisk.Write;
            var description = ToolOutput.RemoveInvisibleTags(tool.Description ?? "");
            _tools.Add(new ExtensionTool(tool.WithName(ToolName(extension.Name, tool.Name)).WithDescription(description), risk, timeout, _toolOptions.MaxOutputChars));
            count++;
        }

        if (!string.IsNullOrWhiteSpace(client.ServerInstructions))
        {
            _instructions[extension.Name] = client.ServerInstructions;
        }

        Log.ExtensionStarted(_logger, extension.Name, count);
        return count;
    }

    /// <summary>Uno strumento di un'estensione: con il suo rischio, un tempo massimo e il limite sull'output.</summary>
    private sealed class ExtensionTool : DelegatingAIFunction
    {
        private readonly TimeSpan _timeout;
        private readonly int _maxOutputChars;
        private readonly Dictionary<string, object?> _properties;

        public ExtensionTool(AIFunction inner, ToolRisk risk, TimeSpan timeout, int maxOutputChars)
            : base(inner)
        {
            _timeout = timeout;
            _maxOutputChars = maxOutputChars;
            _properties = new Dictionary<string, object?>(inner.AdditionalProperties, StringComparer.Ordinal) { [ToolMetadata.RiskKey] = risk };
        }

        public override IReadOnlyDictionary<string, object?> AdditionalProperties => _properties;

        protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_timeout);
            try
            {
                var result = await base.InvokeCoreAsync(arguments, timeout.Token);
                return ToolOutput.Prepare(ToText(result), _maxOutputChars);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return "Errore: lo strumento non ha risposto in tempo.";
            }
        }

        private static string ToText(object? result)
        {
            if (result is not JsonElement element)
            {
                return result?.ToString() ?? "";
            }

            if (element.ValueKind == JsonValueKind.String)
            {
                return element.GetString() ?? "";
            }

            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty("content", out var content)
                || content.ValueKind != JsonValueKind.Array)
            {
                return element.GetRawText();
            }

            var text = new StringBuilder();
            foreach (var block in content.EnumerateArray())
            {
                if (block.TryGetProperty("text", out var value) && value.ValueKind == JsonValueKind.String)
                {
                    text.AppendLine(value.GetString());
                }
            }

            var failed = element.TryGetProperty("isError", out var isError) && isError.ValueKind == JsonValueKind.True;
            return (failed ? "Errore: " : "") + text;
        }
    }
}
