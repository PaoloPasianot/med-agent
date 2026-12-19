using MedAgent.Desktop;
using MedAgent.Presentation.Services;

namespace MedAgent.App.Services;

/// <summary>I programmi del menu Start di questo PC.</summary>
public sealed class ProgramCatalog : IProgramCatalog
{
    public IReadOnlyList<string> Names() => InstalledPrograms.Names();
}
