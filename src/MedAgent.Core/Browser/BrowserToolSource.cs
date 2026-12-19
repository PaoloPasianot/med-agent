using MedAgent.Core.Configuration;
using MedAgent.Core.Tools;
using Microsoft.Extensions.AI;

namespace MedAgent.Core.Browser;

/// <summary>Dà all'agente gli strumenti del browser, se sono accesi nelle impostazioni (FR-320).</summary>
public sealed class BrowserToolSource : IToolSource
{
    private readonly IBrowserHost _host;
    private readonly MedAgentOptions _options;

    public BrowserToolSource(IBrowserHost host, MedAgentOptions options)
    {
        _host = host;
        _options = options;
    }

    public string Name => "browser";

    public bool IsEnabled => _options.Tools.Browser;

    public string? Instructions =>
        "Puoi usare le pagine web nel browser di MedAgent: browser_open apre un indirizzo, browser_look mostra la pagina "
        + "con i controlli numerati, browser_act ne usa uno, un passo alla volta. Password e accessi li fa il medico nella pagina Browser.";

    public string? DisabledNote =>
        "Il browser è spento: non puoi aprire pagine web. Se il medico te lo chiede, digli di accenderlo in Impostazioni, alla voce Browser.";

    public IReadOnlyList<AIFunction> CreateTools() =>
        new BrowserTools(_host, ToolOutput.ScreenLimit(_options)).Create();
}
