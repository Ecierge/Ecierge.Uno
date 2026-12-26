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
    /// Stops following the history.
    /// </summary>
    public void Dispose() => journal.Changed -= OnJournalChanged;

    private void OnJournalChanged(object? sender, JournalChangedEventArgs e) => update();
}