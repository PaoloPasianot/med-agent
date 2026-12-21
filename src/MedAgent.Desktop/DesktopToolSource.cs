using MedAgent.Core.Configuration;
using MedAgent.Core.Tools;
using Microsoft.Extensions.AI;

namespace MedAgent.Desktop;

/// <summary>Dà all'agente gli strumenti del desktop, se sono accesi nelle impostazioni (FR-221).</summary>
public sealed class DesktopToolSource : IToolSource
{
    private readonly MedAgentOptions _options;

    public DesktopToolSource(MedAgentOptions options) => _options = options;

    public string Name => "desktop";

    public bool IsEnabled => _options.Tools.DesktopControl;

    public string? Instructions =>
        "Puoi usare gli altri programmi di questo PC con mouse e tastiera: desktop_windows elenca le finestre, desktop_open apre "
        + "un programma, desktop_look mostra i controlli di una finestra con il loro numero, desktop_act e desktop_keys li usano, un passo alla volta.";

    public string? DisabledNote =>
        "Il controllo del desktop è spento: non puoi usare mouse e tastiera. Se il medico te lo chiede, digli di "
        + "accenderlo in Impostazioni, alla voce Controllo del desktop.";

    public IReadOnlyList<AIFunction> CreateTools() => new DesktopTools(ToolOutput.ScreenLimit(_options)).Create();
}
