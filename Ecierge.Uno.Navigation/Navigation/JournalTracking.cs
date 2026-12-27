namespace Ecierge.Uno.Navigation;

using System;

/// <summary>
/// Runs an action now and after every change of a history, until it is disposed.
/// </summary>
/// <remarks>
/// The history keeps its listeners alive, so what follows the history of a window has to let it go when the window is
/// closed or gets another root navigator.
/// </remarks>
internal sealed class JournalTracking : IDisposable
{
    private readonly NavigationJournal journal;
    private readonly Action update;

    /// <summary>
    /// Starts to follow the history.
    /// </summary>
    /// <param name="journal">The history.</param>
    /// <param name="update">The action, which runs on the thread that changes the history.</param>
    public JournalTracking(NavigationJournal journal, Action update)
    {
        this.journal = journal;
        this.update = update;
        journal.Changed += OnJournalChanged;
        update();
    }

    /// <summary>
    /// Runs an action for a target now and after every change of a history, while the target lives. The history holds
    /// the target only weakly, and the first change after the target is collected stops following the history.
    /// </summary>
    /// <typeparam name="TTarget">The type of the target.</typeparam>
    /// <param name="journal">The history.</param>
    /// <param name="target">The target, which the history must not keep alive.</param>
    /// <param name="update">The action, which is given the target and must not hold it itself.</param>
    /// <returns>What stops following the history when it is disposed.</returns>
    public static JournalTracking WhileAlive<TTarget>(NavigationJournal journal, TTarget target, Action<TTarget> update)
        where TTarget : class
    {
        var reference = new WeakReference<TTarget>(target);
        JournalTracking? tracking = null;
        tracking = new JournalTracking(journal, () =>
        {
            if (reference.TryGetTarget(out var current)) update(current);
            // Nothing is left to update, and the history would keep the tracking as long as the window
            else tracking?.Dispose();
        });
        return tracking;
    }

    /// <summary>
    /// Stops following the history.
    /// </summary>
    public void Dispose() => journal.Changed -= OnJournalChanged;

    private void OnJournalChanged(object? sender, JournalChangedEventArgs e) => update();
}