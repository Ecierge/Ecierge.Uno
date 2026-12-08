namespace Ecierge.Uno.Navigation;

using System;
using System.Collections.Generic;

/// <summary>
/// Knows which navigations of one navigator may still put back the state that they replaced. A navigation that did not
/// happen puts it back unless a newer one has taken the region over: navigations overlap, as when the user goes back
/// while a page is created.
/// </summary>
internal sealed class NavigationAttempts
{
    internal sealed class Attempt(long number, Action undo)
    {
        public long Number { get; } = number;

        public Action Undo { get; set; } = undo;
    }

    private readonly object gate = new();
    // The ones that have not ended, the oldest first
    private readonly List<Attempt> pending = new();
    private long started;
    private long succeeded;
    // Takes back a page whose view was not loaded; kept while a newer navigation, which would replace it, is under way
    private Action? withdrawal;

    /// <summary>
    /// Gets the number of the navigation whose page the region records as shown.
    /// </summary>
    public long Shown
    {
        get
        {
            lock (gate) return succeeded;
        }
    }

    /// <summary>
    /// Asks to take back a page whose view was not loaded. Nothing is asked if a newer navigation has shown its page or
    /// emptied the region since; what is due is given by <see cref="TakeWithdrawal"/>.
    /// </summary>
    /// <param name="shown">The value of <see cref="Shown"/> when the page was recorded.</param>
    /// <param name="withdraw">Takes the page back.</param>
    public void Withdraw(long shown, Action withdraw)
    {
        lock (gate)
        {
            if (shown == succeeded) withdrawal = withdraw;
        }
    }

    /// <summary>
    /// Gets what has to be taken back now. Nothing is due while a navigation that may replace the page is under way.
    /// </summary>
    /// <returns>What takes the page back, only once, or <see langword="null"/>.</returns>
    public Action? TakeWithdrawal()
    {
        lock (gate)
        {
            if (pending.Count > 0) return null;

            var due = withdrawal;
            withdrawal = null;
            return due;
        }
    }

    /// <summary>
    /// Marks the start of a navigation.
    /// </summary>
    /// <param name="undo">Puts back what the navigator had before the navigation.</param>
    /// <returns>The navigation.</returns>
    public Attempt Begin(Action undo)
    {
        lock (gate)
        {
            var attempt = new Attempt(++started, undo);
            pending.Add(attempt);
            return attempt;
        }
    }

    /// <summary>
    /// Marks the end of a navigation that showed its page: the ones that started before it have nothing to put back.
    /// </summary>
    /// <param name="attempt">The navigation.</param>
    /// <returns><see langword="false"/> if a newer navigation showed its page before.</returns>
    public bool Succeed(Attempt attempt)
    {
        lock (gate)
        {
            var isNewest = attempt.Number > succeeded;
            if (isNewest)
            {
                succeeded = attempt.Number;
                withdrawal = null;
            }
            pending.RemoveAll(other => other.Number <= attempt.Number);
            return isNewest;
        }
    }

    /// <summary>
    /// Marks the end of a navigation that did not happen.
    /// </summary>
    /// <param name="attempt">The navigation.</param>
    /// <returns>
    /// What has to be put back now, or <see langword="null"/> if a newer navigation owns the state. A newer one that
    /// has not ended takes over what this one has to put back, in case it does not happen either.
    /// </returns>
    public Action? Abandon(Attempt attempt)
    {
        lock (gate)
        {
            var index = pending.IndexOf(attempt);
            if (index < 0) return null;

            pending.RemoveAt(index);
            if (index == pending.Count) return attempt.Undo;

            var newer = pending[index];
            var undoNewer = newer.Undo;
            newer.Undo = () =>
            {
                undoNewer();
                attempt.Undo();
            };
            return null;
        }
    }

    /// <summary>
    /// Takes the region over without a navigation, as when it is emptied.
    /// </summary>
    public void Overtake()
    {
        lock (gate)
        {
            succeeded = ++started;
            pending.Clear();
            withdrawal = null;
        }
    }
}
