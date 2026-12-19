using System.ComponentModel;
using System.Diagnostics;
using MedAgent.Presentation.Services;

namespace MedAgent.App.Services;

/// <summary>Apre un file o una cartella con il programma che Windows usa di solito (FR-242).</summary>
public sealed class LauncherService : ILauncherService
{
    public void Open(string path)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception e) when (e is Win32Exception or FileNotFoundException or InvalidOperationException)
        {
            // Il file non c'è più, o Windows non sa con che cosa aprirlo: non è un motivo per chiudere MedAgent.
        }
    }
}
