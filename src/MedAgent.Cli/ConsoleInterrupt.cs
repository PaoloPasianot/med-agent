namespace MedAgent.Cli;

/// <summary>Ctrl+C: ferma la risposta in corso; se non c'è niente in corso, chiude il programma (FR-090).</summary>
internal interface IInterrupt
{
    /// <summary>Un segnale che scatta al prossimo Ctrl+C, valido per un turno.</summary>
    CancellationTokenSource BeginTurn();

    void EndTurn();
}

internal sealed class ConsoleInterrupt : IInterrupt, IDisposable
{
    private readonly Lock _gate = new();
    private CancellationTokenSource? _turn;

    public ConsoleInterrupt() => Console.CancelKeyPress += OnCancelKeyPress;

    public CancellationTokenSource BeginTurn()
    {
        lock (_gate)
        {
            return _turn = new CancellationTokenSource();
        }
    }

    public void EndTurn()
    {
        lock (_gate)
        {
            _turn = null;
        }
    }

    public void Dispose() => Console.CancelKeyPress -= OnCancelKeyPress;

    private void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs e)
    {
        lock (_gate)
        {
            if (_turn is { IsCancellationRequested: false } turn)
            {
                // Una risposta in corso: si ferma quella e il programma resta aperto.
                e.Cancel = true;
                turn.Cancel();
            }
        }
    }
}
