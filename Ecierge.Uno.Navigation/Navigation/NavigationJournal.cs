namespace Ecierge.Uno.Navigation;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.ExceptionServices;

/// <summary>
/// One entry of the history: a route from the root to the page that was shown.
/// </summary>
/// <param name="Id">The number of the entry, which is not repeated in the journal. The browser history keeps it.</param>
/// <param name="Path">The route written as text, as it is in the address bar.</param>
/// <param name="Route">
/// The route with its data. The data holds the handles of the entities, not copies of them, so an entry shows the
/// entity as it is now.
/// </param>
[ImplicitKeys(IsEnabled = false)]
public sealed record JournalEntry(long Id, string Path, Routing.Route Route);

/// <summary>
/// What changed in the journal.
/// </summary>
public enum JournalChange
{
    /// <summary>
    /// A new entry was added after the current one.
    /// </summary>
    Pushed,

    /// <summary>
    /// The current entry was replaced by another one.
    /// </summary>
    Replaced,

    /// <summary>
    /// The position in the journal moved to another entry.
    /// </summary>
    Moved,

    /// <summary>
    /// All the entries were removed.
    /// </summary>
    Cleared
}

/// <summary>
/// Describes a change of the journal.
/// </summary>
public sealed class JournalChangedEventArgs : EventArgs
{
    /// <summary>
    /// Describes a change.
    /// </summary>
    /// <param name="change">What changed.</param>
    /// <param name="entry">
    /// The entry that is current after the change, or <see langword="null"/> if the journal is empty.
    /// </param>
    /// <param name="index">The position of the current entry after the change.</param>
    /// <param name="previousIndex">The position of the current entry before the change.</param>
    internal JournalChangedEventArgs(JournalChange change, JournalEntry? entry, int index, int previousIndex)
    {
        Change = change;
        Entry = entry;
        Index = index;
        PreviousIndex = previousIndex;
    }

    /// <summary>
    /// Gets what changed.
    /// </summary>
    public JournalChange Change { get; }

    /// <summary>
    /// Gets the entry that is current after the change, or <see langword="null"/> if the journal is empty.
    /// </summary>
    public JournalEntry? Entry { get; }

    /// <summary>
    /// Gets the position of the current entry after the change.
    /// </summary>
    public int Index { get; }

    /// <summary>
    /// Gets the position of the current entry before the change.
    /// </summary>
    public int PreviousIndex { get; }
}

/// <summary>
/// The history of the routes that the user visited, in the order of the visits, and the position in it. Going back and
/// forward moves the position; a new visit after a move drops the entries that were ahead.
/// </summary>
/// <remarks>
/// <para>
/// There is one journal for a window, whichever navigator showed the page. Every entry is the whole route from the
/// root to the page, so going to an entry shows the page and what contains it.
/// </para>
/// <para>
/// The journal is safe to use from any thread. <see cref="Changed"/> is raised on the thread that made the change.
/// </para>
/// <para>
/// A change that a listener makes while it is told of another one is raised after every listener has been told of that
/// one, so a listener hears of the changes in the order in which they were made, whichever listener made them.
/// </para>
/// <para>
/// A listener that throws does not keep the other listeners from hearing of the changes. The first exception is thrown
/// to whoever made the change, after every listener has been told.
/// </para>
/// </remarks>
public sealed class NavigationJournal
{
    private readonly object gate = new();
    private readonly List<JournalEntry> entries = new();
    private readonly int capacity;
    private int currentIndex = -1;
    private long nextId;

    /// <summary>
    /// The changes that are still to be raised, for every thread that is raising <see cref="Changed"/> now. A queue is
    /// used by its thread only; the dictionary is guarded by the gate.
    /// </summary>
    private readonly Dictionary<int, Queue<JournalChangedEventArgs>> raising = new();

    /// <summary>
    /// Creates an empty journal.
    /// </summary>
    /// <param name="capacity">The number of the entries to keep; the oldest is dropped when a new one does not fit.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is less than 1.</exception>
    public NavigationJournal(int capacity = 100)
    {
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity), "A journal keeps at least one entry.");
        this.capacity = capacity;
    }

    /// <summary>
    /// Gets the identifier of this journal. It is new on every start of the application, so an entry that the browser
    /// kept from an earlier run, as after a reload of the page, is told from the entries of this run.
    /// </summary>
    public string SessionId { get; } = Guid.NewGuid().ToString("N");

    /// <summary>
    /// Raised after the journal changed. The changes are raised one after the other, in the order in which they were
    /// made: a change that a listener makes meanwhile is raised once the listeners have been told of the change that
    /// they are told of now.
    /// </summary>
    public event EventHandler<JournalChangedEventArgs>? Changed;

    /// <summary>
    /// Gets a copy of the entries, the oldest first.
    /// </summary>
    public IReadOnlyList<JournalEntry> Entries
    {
        get
        {
            lock (gate)
            {
                return entries.ToArray();
            }
        }
    }

    /// <summary>
    /// Gets the position of the current entry, or -1 if the journal is empty.
    /// </summary>
    public int CurrentIndex
    {
        get
        {
            lock (gate)
            {
                return currentIndex;
            }
        }
    }

    /// <summary>
    /// Gets the entry of the page that is shown, or <see langword="null"/> if the journal is empty.
    /// </summary>
    public JournalEntry? Current
    {
        get
        {
            lock (gate)
            {
                return currentIndex >= 0 ? entries[currentIndex] : null;
            }
        }
    }

    /// <summary>
    /// Gets a value that tells whether there is an entry before the current one.
    /// </summary>
    public bool CanGoBack
    {
        get
        {
            lock (gate)
            {
                return currentIndex > 0;
            }
        }
    }

    /// <summary>
    /// Gets a value that tells whether there is an entry after the current one.
    /// </summary>
    public bool CanGoForward
    {
        get
        {
            lock (gate)
            {
                return currentIndex >= 0 && currentIndex < entries.Count - 1;
            }
        }
    }

    /// <summary>
    /// Finds the position of the entry with the number.
    /// </summary>
    /// <param name="id">The number of the entry.</param>
    /// <returns>The position, or -1 if the journal has no such entry.</returns>
    public int IndexOf(long id)
    {
        lock (gate)
        {
            return entries.FindIndex(entry => entry.Id == id);
        }
    }

    /// <summary>
    /// Records the route that was shown.
    /// </summary>
    /// <param name="route">The whole route from the root to the page.</param>
    /// <param name="mode">
    /// What to do with the history. <see cref="HistoryMode.Reset"/> removes the entries first, so that the route is the
    /// only one: <see cref="Changed"/> is raised with <see cref="JournalChange.Cleared"/> and then with
    /// <see cref="JournalChange.Pushed"/>.
    /// </param>
    /// <returns>The entry of the route, or <see langword="null"/> if the history is not changed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="route"/> is <see langword="null"/>.</exception>
    public JournalEntry? Record(Routing.Route route, HistoryMode mode)
    {
        route = route ?? throw new ArgumentNullException(nameof(route));
        if (mode == HistoryMode.Skip) return null;

        var changes = new List<JournalChangedEventArgs>();
        JournalEntry entry;
        lock (gate)
        {
            entry = RecordCore(route, mode, changes);
        }

        Raise(changes);
        return entry;
    }

    /// <summary>
    /// Records what a navigation has shown. A route with a dialog gets two entries, the page below the dialog and then
    /// the dialog, so the history is the same whether one navigation opened both or the dialog was opened later: going
    /// back from the dialog, or closing it, leads to its page.
    /// </summary>
    /// <remarks>
    /// The entry of the page is not repeated when it is before the dialog already, or when the dialog stays open and
    /// only a page inside it changes.
    /// </remarks>
    /// <param name="route">The whole route from the root to the page or the dialog.</param>
    /// <param name="mode">What to do with the history, as in <see cref="Record"/>.</param>
    /// <param name="page">
    /// The route of the page, for the entry below a dialog, when it holds handles that <paramref name="route"/> does not;
    /// <see langword="null"/> takes <paramref name="route"/> without its dialog.
    /// </param>
    internal void RecordShown(Routing.Route route, HistoryMode mode, Routing.Route? page = null)
    {
        if (mode == HistoryMode.Skip) return;

        page ??= route.WithoutDialog();
        var hasDialog = page.Segments.Length < route.Segments.Length;
        // The entry of the page can be dropped, so the entry of the dialog keeps the handles of the page too
        if (hasDialog) route = route.WithHandlesOfPage(page);
        var changes = new List<JournalChangedEventArgs>();
        lock (gate)
        {
            if (hasDialog && !page.Segments.IsEmpty && (mode == HistoryMode.Reset || !HasPageBefore(page, route, mode)))
            {
                RecordCore(page, mode, changes);
                mode = HistoryMode.Push;
            }

            RecordCore(route, mode, changes);
        }

        Raise(changes);
    }

    /// <summary>
    /// Tells whether the entries before the one that a dialog gets lead to its page already. Called with the gate held.
    /// </summary>
    private bool HasPageBefore(Routing.Route page, Routing.Route dialog, HistoryMode mode)
    {
        if (currentIndex < 0) return false;

        // The step of the dialog, and the one of its data
        var steps = page.Segments.Length + 1;
        if (steps < dialog.Segments.Length && dialog.Segments[steps] is Routing.DataSegmentInstance) steps++;
        if (entries[currentIndex].Route.CommonPrefixLength(dialog) >= steps) return true;

        return mode == HistoryMode.Replace && currentIndex > 0 && entries[currentIndex - 1].Route.IsSameLocationAs(page);
    }

    /// <summary>
    /// Records one route and adds what has to be announced to the changes. Called with the gate held.
    /// </summary>
    private JournalEntry RecordCore(Routing.Route route, HistoryMode mode, List<JournalChangedEventArgs> changes)
    {
        if (mode == HistoryMode.Reset)
        {
            // Nothing is left to replace, so the route is pushed as the first entry
            if (entries.Count > 0)
            {
                changes.Add(new JournalChangedEventArgs(JournalChange.Cleared, null, -1, currentIndex));
                entries.Clear();
                currentIndex = -1;
            }

            mode = HistoryMode.Push;
        }

        JournalEntry entry;
        var current = currentIndex >= 0 ? entries[currentIndex] : null;
        if (current is not null && current.Route.IsSameLocationAs(route))
        {
            // The same location again, for example a dialog that the history does not keep: only the route is
            // fresher, and the browser history needs no new entry
            entry = current with { Route = route };
            entries[currentIndex] = entry;
            return entry;
        }

        var previous = currentIndex;
        entry = new JournalEntry(nextId++, route.ToPath(), route);
        if (mode == HistoryMode.Replace && current is not null)
        {
            entries[currentIndex] = entry;
            changes.Add(new JournalChangedEventArgs(JournalChange.Replaced, entry, currentIndex, previous));
            return entry;
        }

        if (currentIndex < entries.Count - 1)
        {
            entries.RemoveRange(currentIndex + 1, entries.Count - currentIndex - 1);
        }

        entries.Add(entry);
        currentIndex = entries.Count - 1;
        if (entries.Count > capacity)
        {
            entries.RemoveAt(0);
            currentIndex--;
            previous--;
        }

        changes.Add(new JournalChangedEventArgs(JournalChange.Pushed, entry, currentIndex, previous));
        return entry;
    }

    /// <summary>
    /// Moves the position by a number of entries.
    /// </summary>
    /// <param name="delta">The number of entries; negative goes back.</param>
    /// <exception cref="ArgumentOutOfRangeException">There is no entry at the new position.</exception>
    public void Move(int delta)
    {
        JournalChangedEventArgs? args;
        lock (gate)
        {
            // The position and the move are read and written under one lock, so that concurrent moves add up
            args = SetPosition(currentIndex + delta);
        }

        Announce(args);
    }

    /// <summary>
    /// Moves the position to an entry.
    /// </summary>
    /// <param name="index">The position of the entry.</param>
    /// <exception cref="ArgumentOutOfRangeException">There is no entry at the position.</exception>
    public void MoveTo(int index)
    {
        JournalChangedEventArgs? args;
        lock (gate)
        {
            args = SetPosition(index);
        }

        Announce(args);
    }

    /// <summary>
    /// Moves the position to the entry with the number.
    /// </summary>
    /// <param name="id">The number of the entry.</param>
    /// <returns><see langword="true"/> if the journal has the entry.</returns>
    public bool TryMoveTo(long id)
    {
        // The position changes under the lock, without the event. The event follows after the lock is released, so
        // that whoever listens to it can read the journal or navigate
        if (!TryMoveQuietlyTo(id, out var change)) return false;

        Announce(change);
        return true;
    }

    /// <summary>
    /// Moves as <see cref="TryMoveTo"/> does and leaves the announcement to the caller, which may hold a lock of its
    /// own meanwhile.
    /// </summary>
    /// <param name="id">The number of the entry.</param>
    /// <param name="change">What the caller has to give to <see cref="Announce"/>.</param>
    /// <returns><see langword="true"/> if the journal has the entry.</returns>
    internal bool TryMoveQuietlyTo(long id, out JournalChangedEventArgs? change)
    {
        lock (gate)
        {
            // Found and moved to under one lock, so that an entry that is dropped meanwhile cannot shift the position
            var index = entries.FindIndex(entry => entry.Id == id);
            change = index < 0 ? null : SetPosition(index);
            return index >= 0;
        }
    }

    /// <summary>
    /// Raises <see cref="Changed"/> for a change that was made without it.
    /// </summary>
    /// <param name="change">The change, or <see langword="null"/> if the position stayed.</param>
    internal void Announce(JournalChangedEventArgs? change)
    {
        if (change is not null) Raise([change]);
    }

    /// <summary>
    /// Raises <see cref="Changed"/> for the changes, in order. When the thread is raising it already, as a listener
    /// changes the journal, the changes wait until the listeners have been told of the change that they are told of now,
    /// so that none of them hears of a later change before an earlier one. Every listener is told of every change, also
    /// when one of them throws; the first exception is thrown after that.
    /// </summary>
    /// <param name="changes">The changes, in the order in which they were made.</param>
    private void Raise(IReadOnlyCollection<JournalChangedEventArgs> changes)
    {
        if (changes.Count == 0) return;

        var thread = Environment.CurrentManagedThreadId;
        Queue<JournalChangedEventArgs>? queue;
        lock (gate)
        {
            if (raising.TryGetValue(thread, out queue))
            {
                foreach (var change in changes) queue.Enqueue(change);
                return;
            }

            raising.Add(thread, queue = new(changes));
        }

        ExceptionDispatchInfo? failure = null;
        try
        {
            while (queue.TryDequeue(out var change))
            {
                // The change is made already, so a listener that fails keeps nothing from the others
                foreach (var listener in Delegate.EnumerateInvocationList(Changed))
                {
                    try
                    {
                        listener(this, change);
                    }
#pragma warning disable CA1031 // Do not catch general exception types
                    catch (Exception ex)
#pragma warning restore CA1031 // Do not catch general exception types
                    {
                        // One failure is thrown to whoever made the change, so a later one is only traced
                        if (failure is null) failure = ExceptionDispatchInfo.Capture(ex);
                        else Trace.TraceError("A listener of the change of the journal failed: {0}", ex);
                    }
                }
            }
        }
        finally
        {
            lock (gate)
            {
                raising.Remove(thread);
            }
        }

        failure?.Throw();
    }

    /// <summary>
    /// Finds the entry that is a number of entries away from the current one. The position and the entry are read
    /// together.
    /// </summary>
    /// <param name="delta">The number of entries; negative goes back.</param>
    /// <returns>The entry, or <see langword="null"/> if there is none.</returns>
    internal JournalEntry? EntryAt(int delta)
    {
        lock (gate)
        {
            var index = currentIndex + delta;
            return index >= 0 && index < entries.Count ? entries[index] : null;
        }
    }

    /// <summary>
    /// Moves the position. Called with the gate held.
    /// </summary>
    /// <param name="index">The new position.</param>
    /// <returns>What to announce, or <see langword="null"/> if the position stays.</returns>
    private JournalChangedEventArgs? SetPosition(int index)
    {
        if (index < 0 || index >= entries.Count)
            throw new ArgumentOutOfRangeException(nameof(index), index, "The journal has no entry at this position.");
        if (index == currentIndex) return null;

        var previous = currentIndex;
        currentIndex = index;
        return new JournalChangedEventArgs(JournalChange.Moved, entries[index], index, previous);
    }

    /// <summary>
    /// Removes all the entries.
    /// </summary>
    public void Clear()
    {
        JournalChangedEventArgs args;
        lock (gate)
        {
            if (entries.Count == 0) return;
            var previous = currentIndex;
            entries.Clear();
            currentIndex = -1;
            args = new JournalChangedEventArgs(JournalChange.Cleared, null, -1, previous);
        }

        Announce(args);
    }
}
