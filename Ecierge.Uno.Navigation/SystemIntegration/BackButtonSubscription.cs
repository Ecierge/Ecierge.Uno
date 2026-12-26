namespace Ecierge.Uno.Navigation;

using System;

using Microsoft.UI.Dispatching;

/// <summary>
/// Listens to the back button of the system while the history has an entry to go back to.
/// </summary>
/// <remarks>
/// Android 16 and later hands Back to the application whenever somebody listens, whether or not the listener takes it,
/// so a handler that stayed while there was nothing to go back to would keep the user in the application.
/// </remarks>
internal sealed class BackButtonSubscription : IDisposable
{
    private readonly NavigationJournal journal;
    private readonly INavigationDispatcher dispatcher;
    private readonly Action<bool> listen;
    private bool listening;
    private bool disposed;

    /// <summary>
    /// Starts to follow the history.
    /// </summary>
    /// <param name="journal">The history.</param>
    /// <param name="dispatcher">The thread of the user interface, which the handler is added and removed on.</param>
    /// <param name="listen">
    /// Adds the handler of the back button when it is given <see langword="true"/>, and removes it otherwise.
    /// </param>
    public BackButtonSubscription(NavigationJournal journal, INavigationDispatcher dispatcher, Action<bool> listen)
    {
        this.journal = journal;
        this.dispatcher = dispatcher;
        this.listen = listen;
        journal.Changed += OnJournalChanged;
        Update();
    }

    /// <summary>
    /// Removes the handler and stops following the history.
    /// </summary>
    public void Dispose()
    {
        if (disposed) return;

        disposed = true;
        journal.Changed -= OnJournalChanged;
        Update();
    }

    private void OnJournalChanged(object? sender, JournalChangedEventArgs e) => Update();

    private void Update()
    {
        if (dispatcher.HasThreadAccess) Apply();
        else dispatcher.TryEnqueue(DispatcherQueuePriority.Normal, Apply);
    }

    private void Apply()
    {
        var wanted = !disposed && journal.CanGoBack;
        if (wanted == listening) return;

        listening = wanted;
        listen(wanted);
    }
}
