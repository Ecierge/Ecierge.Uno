namespace Ecierge.Uno.Navigation;

using System;
using System.Collections.Generic;
using System.Threading;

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
    /// <param name="route">The route from the root to the page of the navigation.</param>
    /// <param name="undo">Puts back what the navigator had before the navigation.</param>
    /// <param name="putBack">Puts back the entities of the scope from before the navigation.</param>
    /// <param name="order">The order of the navigation of the route (see <see cref="Order"/>).</param>
    internal sealed class Attempt(long number, Routing.Route route, Action undo, Action putBack, long order = 0)
    {
        /// <summary>
        /// Gets or sets the order in which the navigation of the route that this is a step of was started in the window, or
        /// 0 for a request that is a step of none. A page that a later navigation finds shown gets the order of that one.
        /// </summary>
        public long Order { get; set; } = order;

        /// <summary>
        /// Gets the number of the navigation. A newer navigation has a greater one.
        /// </summary>
        public long Number { get; } = number;

        /// <summary>
        /// Gets the route from the root to the page of the navigation, which the region has once the page is shown.
        /// </summary>
        public Routing.Route Route { get; } = route;

        /// <summary>
        /// Gets or sets what puts the replaced state back, also for the older navigations that did not happen either.
        /// </summary>
        public Action Undo { get; set; } = undo;

        /// <summary>
        /// Gets or sets what puts the entities of the scope back once the page of the navigation is shown, in case its
        /// view is not loaded, also for the older navigations that did not happen.
        /// </summary>
        public Action PutBack { get; set; } = putBack;

        /// <summary>
        /// Gets what is cancelled when the page of the navigation is taken out of the region. A view that is taken out
        /// before it is loaded never loads, so nobody may wait for it any more.
        /// </summary>
        public CancellationTokenSource Removed { get; } = new();

        /// <summary>
        /// Gets or sets the number of the page of the navigation (see <see cref="Shown"/>), or <see langword="null"/>
        /// while it has none.
        /// </summary>
        public long? Page { get; set; }

        /// <summary>
        /// Gets or sets a value that tells whether the navigation ended without creating its page. One that found the page
        /// shown already did too, and has the number of that page.
        /// </summary>
        public bool IsAbandoned { get; set; }
    }

    /// <summary>
    /// Takes back a page whose view was not loaded.
    /// </summary>
    /// <param name="RemovePage">Removes the page from the region and tells whether it did.</param>
    /// <param name="PutBack">
    /// Puts back the state from before the page, and from before the pages that it replaced and whose views were not
    /// loaded either, or <see langword="null"/> if there is none. It runs only if the page was removed: a page that
    /// stays is shown still, with its state.
    /// </param>
    private sealed record Withdrawal(Func<bool> RemovePage, Action? PutBack);

    private readonly object gate = new();

    /// <summary>
    /// The ones that have not ended, the oldest first.
    /// </summary>
    private readonly List<Attempt> pending = new();
    private Attempt? latest;
    private long started;
    private long succeeded;

    /// <summary>
    /// The number of the newest navigation that has shown its page, or of the emptying of the region if that came later.
    /// Taking a page back because its view was not loaded does not count, unlike in <see cref="succeeded"/>.
    /// </summary>
    private long overtaken;
    private Attempt page = new(0, Routing.Route.Empty, static () => { }, static () => { });
    private Attempt? opening;

    /// <summary>
    /// The number of the page that the region records as shown. It is not the number of its navigation: the view of an
    /// older navigation can be created after that of a newer one, and then replaces it.
    /// </summary>
    private long shownPage;

    /// <summary>
    /// Takes back a page whose view was not loaded; kept while a newer navigation, which would replace it, is under
    /// way, unless the view loads or another page is shown meanwhile.
    /// </summary>
    private Withdrawal? withdrawal;

    /// <summary>
    /// Puts back the state from before the page that the region records as shown, from before the older navigations
    /// that had shown no page by then, and from before the pages that it replaced and whose views had not loaded; kept
    /// until the view of the page has loaded, in case it is not loaded either. A page keeps it also when a newer one
    /// replaces it before its view has loaded or has timed out.
    /// </summary>
    private Action? putBackUnloaded;

    /// <summary>
    /// The numbers of the pages that were taken back because their views were not loaded.
    /// </summary>
    private readonly HashSet<long> takenBack = new();

    /// <summary>
    /// Gets the number of the page that the region records as shown. Every page has its own; a navigation that finds its
    /// page shown already gets the number of that page.
    /// </summary>
    public long Shown
    {
        get
        {
            lock (gate)
            {
                return shownPage;
            }
        }
    }

    /// <summary>
    /// Gets the navigation whose page the region records as shown, the one that <see cref="Shown"/> is the number of the
    /// page of. After the region was emptied it is a navigation without a page.
    /// </summary>
    public Attempt Page
    {
        get
        {
            lock (gate)
            {
                return page;
            }
        }
    }

    /// <summary>
    /// Gets the navigation of the page that a region attached now is inside of: the one that is created, or
    /// <see cref="Page"/> when none is.
    /// </summary>
    public Attempt PageAround
    {
        get
        {
            lock (gate)
            {
                return opening ?? page;
            }
        }
    }

    /// <summary>
    /// Marks that the page of a navigation is created now.
    /// </summary>
    /// <param name="attempt">The navigation.</param>
    public void Open(Attempt attempt)
    {
        lock (gate)
        {
            opening = attempt;
        }
    }

    /// <summary>
    /// Marks that the creation of the page of a navigation has ended, with a page or without.
    /// </summary>
    /// <param name="attempt">The navigation.</param>
    public void Close(Attempt attempt)
    {
        lock (gate)
        {
            if (opening == attempt) opening = null;
        }
    }

    /// <summary>
    /// Gets the number of the newest navigation that has started. A navigation that has to wait for the thread of the user
    /// interface reads it before the wait, and asks <see cref="IsOvertakenSince"/> after it.
    /// </summary>
    public long Started
    {
        get
        {
            lock (gate)
            {
                return started;
            }
        }
    }

    /// <summary>
    /// Gets the newest navigation that has started, or <see langword="null"/> if none has. A request that a page makes
    /// while it is created reads it to know the navigation that creates the page, which is the newest one unless another
    /// has started since.
    /// </summary>
    public Attempt? Latest
    {
        get
        {
            lock (gate)
            {
                return latest;
            }
        }
    }

    /// <summary>
    /// Gets the newest navigation that has not ended and may give the region another page, or <see langword="null"/> if
    /// none is under way.
    /// </summary>
    public Attempt? Pending
    {
        get
        {
            lock (gate)
            {
                return pending.Count > 0 ? pending[^1] : null;
            }
        }
    }

    /// <summary>
    /// Tells whether the region was given another page, or was emptied, after it recorded a page. Taking a page back
    /// because its view was not loaded does not replace it: a repeat that waited for the same view has failed too. A
    /// page that the region is given or is emptied of after that does.
    /// </summary>
    /// <param name="shown">The value of <see cref="Shown"/> when the page was recorded.</param>
    /// <returns><see langword="true"/> if the page was replaced.</returns>
    public bool IsReplaced(long shown)
    {
        lock (gate)
        {
            // Taking the page back gave the region the next number, which it has while nothing else happens to it
            return shown != shownPage && !(takenBack.Contains(shown) && shownPage == shown + 1);
        }
    }

    /// <summary>
    /// Tells whether a newer navigation has shown its page or has emptied the region since a navigation started.
    /// </summary>
    /// <param name="attempt">The navigation, whose page is not shown yet.</param>
    /// <returns><see langword="true"/> if the page of the navigation would take the place of a newer one.</returns>
    public bool IsOvertaken(Attempt attempt)
    {
        lock (gate)
        {
            return attempt.Number <= succeeded;
        }
    }

    /// <summary>
    /// Asks to take back a page whose view was not loaded. Nothing is asked if another page was shown or the region was
    /// emptied since; what is due is given by <see cref="TakeWithdrawal"/>. A request that is due already is kept: a
    /// repeat of the navigation that waits for the same view asks for the same page.
    /// </summary>
    /// <param name="shown">The value of <see cref="Shown"/> when the page was recorded.</param>
    /// <param name="removePage">Removes the page from the region and tells whether it did.</param>
    public void Withdraw(long shown, Func<bool> removePage)
    {
        lock (gate)
        {
            if (shown != shownPage || withdrawal is not null) return;

            withdrawal = new Withdrawal(removePage, putBackUnloaded);
        }
    }

    /// <summary>
    /// Marks that the view of a page has loaded. What it and the pages that it replaced would put back is not needed
    /// any more, and the page is not taken back: a repeat of its navigation, which is skipped, can find the view loaded
    /// after the navigation that showed the page stopped waiting for it.
    /// </summary>
    /// <param name="shown">The value of <see cref="Shown"/> when the page was recorded.</param>
    public void Loaded(long shown)
    {
        lock (gate)
        {
            if (shown != shownPage) return;

            putBackUnloaded = null;
            withdrawal = null;
        }
    }

    /// <summary>
    /// Gets a value that tells whether there is a page to take back, now or after the navigations under way.
    /// </summary>
    public bool HasWithdrawal
    {
        get
        {
            lock (gate)
            {
                return withdrawal is not null;
            }
        }
    }

    /// <summary>
    /// Gets a value that tells whether there is a page to take back now (see <see cref="TakeWithdrawal"/>).
    /// </summary>
    public bool IsWithdrawalDue
    {
        get
        {
            lock (gate)
            {
                return pending.Count == 0 && withdrawal is not null;
            }
        }
    }

    /// <summary>
    /// Leaves a page whose view was not loaded where it is, because a dialog stays over it. What the page would put back is
    /// kept, in case the view of the page that replaces it is not loaded either.
    /// </summary>
    public void KeepUnloaded()
    {
        lock (gate)
        {
            withdrawal = null;
        }
    }

    /// <summary>
    /// Tells whether a page was taken back because its view was not loaded.
    /// </summary>
    /// <param name="shown">The value of <see cref="Shown"/> when the page was recorded.</param>
    /// <returns><see langword="true"/> if the page was taken back.</returns>
    public bool IsTakenBack(long shown)
    {
        lock (gate)
        {
            return takenBack.Contains(shown);
        }
    }

    /// <summary>
    /// Gets what has to be taken back now. Nothing is due while a navigation that may replace the page is under way.
    /// The caller is on the thread of the user interface and takes it back at once: a navigation that shows its page
    /// later could not stop it any more. The region counts as taken over then, as by <see cref="Overtake"/>.
    /// </summary>
    /// <returns>What takes the page back, only once, or <see langword="null"/>.</returns>
    public Action? TakeWithdrawal()
    {
        lock (gate)
        {
            if (pending.Count > 0 || withdrawal is not { } due) return null;

            // A repeat of the navigation that still waits for the same view must not take the page back once more and
            // put back the entities that it found, which are those of the page
            takenBack.Add(shownPage);
            var overtakenBefore = overtaken;
            Overtake();
            // The region is free now for a navigation that waits for the thread of the user interface
            overtaken = overtakenBefore;
            return () =>
            {
                // A region that cannot take the page out goes on showing it: what it recorded and the entities stay
                if (due.RemovePage()) due.PutBack?.Invoke();
            };
        }
    }

    /// <summary>
    /// Marks the start of a navigation.
    /// </summary>
    /// <param name="route">The route from the root to the page of the navigation.</param>
    /// <param name="undo">Puts back what the navigator had before the navigation.</param>
    /// <param name="putBack">Puts back the entities of the scope from before the navigation.</param>
    /// <param name="order">The order of the navigation of the route (see <see cref="Attempt.Order"/>).</param>
    /// <returns>The navigation.</returns>
    public Attempt Begin(Routing.Route route, Action undo, Action putBack, long order = 0)
    {
        lock (gate)
        {
            var attempt = new Attempt(++started, route, undo, putBack, order);
            pending.Add(attempt);
            latest = attempt;
            return attempt;
        }
    }

    /// <summary>
    /// Marks the end of a navigation that showed its page: the ones that started before it have nothing to put back. It is
    /// called on the thread of the user interface right after the page was shown, so the pages get their numbers in the
    /// order in which they are on the screen. A page whose view has not loaded, or was not loaded in time, is not taken
    /// back any more, but what it would put back is kept with what the new page puts back, until the view of the new page
    /// has loaded. So is what the older navigations that have not ended would put back, which have shown no page. A
    /// navigation that shows its page after a newer one did replaces that page, unless it was left.
    /// </summary>
    /// <param name="attempt">The navigation.</param>
    /// <param name="isLeft">Whether nobody waits for the page any more.</param>
    /// <param name="replaced">
    /// The navigation whose page was there. When that page is taken out, unlike the page of an item that a selector hides,
    /// its <see cref="Attempt.Removed"/> is for the caller to cancel, after the region has recorded the new page: whoever
    /// waited for the view goes on then and reads what is shown.
    /// </param>
    /// <returns>
    /// <see langword="false"/> if the region keeps the page of another navigation, as this one was left.
    /// </returns>
    public bool Succeed(Attempt attempt, bool isLeft, out Attempt replaced)
    {
        lock (gate)
        {
            var isNewest = attempt.Number > succeeded;
            if (isNewest)
            {
                succeeded = attempt.Number;
                overtaken = attempt.Number;

                // The page that is replaced may be one whose view has not loaded yet or was not loaded in time, with or
                // without a withdrawal asked for. If the view of the new page is not loaded either, the new navigation
                // is put back first, then the older ones under way, which have shown no page, and then the replaced
                // page. The pending ones are the oldest first, so each goes before those that are there already
                foreach (var older in pending)
                {
                    if (older.Number <= attempt.Number) putBackUnloaded = older.PutBack + putBackUnloaded;
                }
            }
            pending.RemoveAll(other => other.Number <= attempt.Number);
            replaced = page;
            if (!isNewest && isLeft) return false;

            attempt.Page = ++shownPage;
            withdrawal = null;
            page = attempt;
            return true;
        }
    }

    /// <summary>
    /// Gives the page that the region records as shown the next number, because a navigation that found the page shown
    /// already has given it another value. The page of the value before is gone then, also when a later navigation gives
    /// the page that value again.
    /// </summary>
    public void Renew()
    {
        lock (gate)
        {
            shownPage++;
        }
    }

    /// <summary>
    /// Gets the number of the page of a navigation: the one that <see cref="Succeed"/> gave the page that the navigation
    /// showed, or for one that found its page shown already, the number of the page that the region has now.
    /// </summary>
    /// <param name="attempt">The navigation.</param>
    /// <returns>The number of the page.</returns>
    public long Record(Attempt attempt)
    {
        lock (gate)
        {
            if (attempt.Page is null) page.Order = Math.Max(page.Order, attempt.Order);
            return attempt.Page ??= shownPage;
        }
    }

    /// <summary>
    /// Tells whether a navigation that started later has shown its page, or the region was emptied, since the number was
    /// read. A navigation that waited for the thread of the user interface meanwhile must not replace that.
    /// </summary>
    /// <param name="started">The value of <see cref="Started"/> before the wait.</param>
    /// <returns><see langword="true"/> if the region shows what a newer navigation or the emptying put there.</returns>
    public bool IsOvertakenSince(long started)
    {
        lock (gate)
        {
            return overtaken > started;
        }
    }

    /// <summary>
    /// Tells whether the region does not show the page of the navigation any more, or will not show it. Once that page
    /// has its number, which it gets when it is shown, any other page replaces it, also one of a navigation that started
    /// before, and so does emptying the region. Until then only a newer navigation does that has shown its page, or
    /// emptying the region, and a page that was not created is never shown.
    /// </summary>
    /// <param name="attempt">The navigation.</param>
    /// <returns><see langword="true"/> if the region has something else instead of the page of the navigation.</returns>
    public bool IsPageLost(Attempt attempt)
    {
        lock (gate)
        {
            return attempt.Page is { } page ? page != shownPage : attempt.IsAbandoned || succeeded > attempt.Number;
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
            attempt.IsAbandoned = true;
            var index = pending.IndexOf(attempt);
            if (index < 0) return null;

            pending.RemoveAt(index);
            if (index == pending.Count) return attempt.Undo;

            var newer = pending[index];
            newer.Undo += attempt.Undo;
            newer.PutBack += attempt.PutBack;
            return null;
        }
    }

    /// <summary>
    /// Takes the region over without a navigation, as when it is emptied. Nobody waits for the view of the page that was
    /// there any more.
    /// </summary>
    /// <returns>
    /// The navigation whose page was there. Its <see cref="Attempt.Removed"/> is for the caller to cancel, after the region
    /// has forgotten the page: whoever waited for the view goes on then and reads what is shown.
    /// </returns>
    public Attempt Overtake()
    {
        lock (gate)
        {
            succeeded = ++started;
            overtaken = succeeded;
            shownPage++;
            pending.Clear();
            withdrawal = null;
            putBackUnloaded = null;
            var replaced = page;
            page = new(succeeded, Routing.Route.Empty, static () => { }, static () => { });
            return replaced;
        }
    }
}
