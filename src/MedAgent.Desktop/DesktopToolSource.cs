using MedAgent.Core.Configuration;
using MedAgent.Core.Tools;
using Microsoft.Extensions.AI;

namespace MedAgent.Desktop;

/// <summary>Dà all'agente gli strumenti del desktop, se sono accesi nelle impostazioni (FR-221).</summary>
public sealed class DesktopToolSource : IToolSource
{
    private readonly ToolOptions _options;

    public DesktopToolSource(ToolOptions options) => _options = options;

    public string Name => "desktop";

    public bool IsEnabled => _options.DesktopControl;

    public string? Instructions =>
        "Puoi usare gli altri programmi di questo PC. Prima desktop_windows per vedere le finestre, poi desktop_look "
        + "per vedere i controlli di una finestra con il loro numero, poi desktop_act o desktop_keys, un passo alla volta. "
        + "Dopo ogni azione guarda di nuovo la finestra. Ogni azione chiede conferma al medico.";

    public string? DisabledNote =>
        "Il controllo del desktop è spento: non puoi usare mouse e tastiera. Se il medico te lo chiede, digli di "
        + "accenderlo in Impostazioni, alla voce Controllo del desktop.";

    public IReadOnlyList<AIFunction> CreateTools() => new DesktopTools(_options.MaxOutputChars).Create();
}
