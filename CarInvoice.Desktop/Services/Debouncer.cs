namespace CarInvoice.Desktop.Services;

/// <summary>
/// "Only the latest request counts": each <see cref="Restart"/> cancels the token handed out before it.
/// Used for live search and the chassis lookup while typing.
/// </summary>
public sealed class Debouncer
{
    private CancellationTokenSource? _cts;

    public CancellationToken Restart()
    {
        var next = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref _cts, next);
        if (previous is not null)
        {
            // Not disposed: work that already holds this token may still register on it.
            previous.Cancel();
        }
        return next.Token;
    }

    /// <summary>Waits <paramref name="delay"/>; false when a newer request superseded this one meanwhile.</summary>
    public async Task<(bool Proceed, CancellationToken Token)> WaitAsync(TimeSpan delay)
    {
        var token = Restart();
        try
        {
            await Task.Delay(delay, token);
            return (true, token);
        }
        catch (OperationCanceledException)
        {
            return (false, token);
        }
    }

    public void Cancel() => Interlocked.Exchange(ref _cts, null)?.Cancel();
}
