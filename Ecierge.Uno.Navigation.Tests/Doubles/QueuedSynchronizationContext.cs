namespace Ecierge.Uno.Navigation.Tests.Doubles;

using System.Collections.Concurrent;

/// <summary>
/// The thread of the user interface as an <c>async void</c> method sees it: what is posted to it waits until a test runs
/// it, and an exception that leaves such a method is posted to it too, to be thrown where nobody catches it.
/// </summary>
internal sealed class QueuedSynchronizationContext : SynchronizationContext
{
    private readonly BlockingCollection<Action> posted = new();

    /// <summary>
    /// Gets the exceptions of the posted work. On the thread of the user interface nobody catches them.
    /// </summary>
    public List<Exception> Unhandled { get; } = new();

    /// <inheritdoc/>
    public override void Post(SendOrPostCallback d, object? state) => posted.Add(() => d(state));

    /// <summary>
    /// Runs code on this thread, so that what the <c>async void</c> methods that it starts do later is posted here.
    /// </summary>
    /// <param name="work">The code.</param>
    public void Run(Action work)
    {
        var previous = Current;
        SetSynchronizationContext(this);
        try
        {
            work();
        }
        finally
        {
            SetSynchronizationContext(previous);
        }
    }

    /// <summary>
    /// Waits for work to be posted and runs it.
    /// </summary>
    /// <param name="timeout">How long to wait.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns><see langword="true"/> if there was work in time.</returns>
    public bool TryRunNext(TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (!posted.TryTake(out var work, (int)timeout.TotalMilliseconds, cancellationToken)) return false;

        try
        {
            Run(work);
        }
        catch (Exception ex)
        {
            Unhandled.Add(ex);
        }

        return true;
    }
}
