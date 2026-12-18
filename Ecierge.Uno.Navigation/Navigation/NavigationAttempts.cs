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
    /// <summary>
    /// A navigation that puts back what it replaced when it does not happen.
    /// </summary>
    /// <param name="number">The number of the navigation.</param>
    /// <param name="undo">Puts back what the navigator had before the navigation.</param>
    internal sealed class Attempt(long number, Action undo)
    {
        /// <summary>
        /// Gets the number of the navigation. A newer navigation has a greater one.
        /// </summary>
        public long Number { get; } = number;

        /// <summary>
        /// Gets or sets what puts the replaced state back, also for the older navigations that did not happen either.
        /// </summary>
        public Action Undo { get; set; } = undo;
    }

    private readonly object gate = new();

    /// <summary>
    /// The ones that have not ended, the oldest first.
    /// </summary>
    private readonly List<Attempt> pending = new();
    private long started;
    private long succeeded;

    /// <summary>
    /// Gets the number of the navigation whose page the region shows.
    /// </summary>
    public long Shown
    {
        get
        {
            lock (gate)
            {
                return succeeded;
            }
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
            if (isNewest) succeeded = attempt.Number;
            pending.RemoveAll(other => other.Number <= attempt.Number);
            return isNewest;
        }
    }

    /// <summary>
    /// Tells whether a newer navigation has shown its page, or the region was taken over, after the navigation started.
    /// </summary>
    /// <param name="attempt">The navigation.</param>
    /// <returns><see langword="true"/> if the region shows what a newer navigation or a takeover put there.</returns>
    public bool IsOvertaken(Attempt attempt)
    {
        lock (gate)
        {
            return succeeded > attempt.Number;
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
        }
    }
}
