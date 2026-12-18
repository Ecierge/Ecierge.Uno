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
    /// <param name="undo">Puts back what the navigator had before the navigation.</param>
    /// <param name="putBack">Puts back the entities of the scope from before the navigation.</param>
    /// <param name="order">The order of the navigation of the route (see <see cref="Order"/>).</param>
    internal sealed class Attempt(long number, Routing.Route route, Action undo, Action putBack, long order = 0)
    {
        /// <summary>
        /// Gets the order in which the navigation of the route that this is a step of was started in the window, or 0 for a
        /// request that is a step of none.
        /// </summary>
        public long Order { get; } = order;

        /// <summary>
        /// Gets the number of the navigation. A newer navigation has a greater one.
        /// </summary>
        public long Number { get; } = number;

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
        /// Gets or sets the place of the page of the navigation in the order in which the pages were shown (see
        /// <see cref="Show"/>), or <see langword="null"/> while it has none.
        /// </summary>
        public long? Order { get; set; }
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
    private Attempt page = new(0, static () => { }, static () => { });
    private Attempt? opening;

    /// <summary>
    /// The number of the page that the region records as shown. It is not the number of its navigation: the view of an
    /// older navigation can be created after that of a newer one, and then replaces it.
    /// </summary>
    private long shownPage;

    /// <summary>
    /// The number of the pages that the thread of the user interface has shown, or has found shown already.
    /// </summary>
    private long shows;

    /// <summary>
    /// The place in that order of the last page that was shown in place of what the region showed.
    /// </summary>
    private long replacing;

    /// <summary>
    /// The request whose page was shown or found last.
    /// </summary>
    private NavigationRequest? lastShown;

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
    /// The number of the page that was taken back last because its view was not loaded, or <see langword="null"/> while
    /// none was. A page that the control restored has the first number, which no navigation gave it.
    /// </summary>
    private long? takenBack;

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
    /// Gets a value that tells whether a navigation that may give the region another page has not ended.
    /// </summary>
    public bool HasPending
    {
        get
        {
            lock (gate)
            {
                return pending.Count > 0;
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
            return shown != shownPage && !(shown == takenBack && shownPage == takenBack + 1);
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
            takenBack = shownPage;
            Overtake();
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
    /// Marks that the thread of the user interface has shown the page of a navigation, or has found it shown already. It
    /// is called there right after that, so the calls are in the order of the pages on the screen. The navigations can
    /// go on in another order.
    /// </summary>
    /// <param name="attempt">The navigation.</param>
    /// <param name="request">The request of the page.</param>
    /// <param name="isNewPage">Whether the page replaced what the region showed.</param>
    public void Show(Attempt attempt, NavigationRequest request, bool isNewPage)
    {
        lock (gate)
        {
            attempt.Order = ++shows;
            lastShown = request;
            if (isNewPage) replacing = shows;
        }
    }

    /// <summary>
    /// Tells whether another page was shown in place of that of the navigation, whether or not it is recorded already.
    /// </summary>
    /// <param name="attempt">The navigation.</param>
    /// <returns><see langword="true"/> if the screen has another page.</returns>
    public bool IsShownOver(Attempt attempt)
    {
        lock (gate)
        {
            return attempt.Order < replacing;
        }
    }

    /// <summary>
    /// Gets the request whose page was shown or found last, if that happened after the page of the navigation was.
    /// </summary>
    /// <param name="attempt">The navigation.</param>
    /// <returns>The newer request, or <see langword="null"/> if there is none.</returns>
    public NavigationRequest? ShownAfter(Attempt attempt)
    {
        lock (gate)
        {
            return attempt.Order < shows ? lastShown : null;
        }
    }

    /// <summary>
    /// Marks that a navigation has put its page into the region: the ones that started before it have nothing to put back,
    /// and nobody waits for the view of the page that was there. A page whose view has not loaded, or was not loaded in
    /// time, is not taken back any more, but what it would put back is kept with what the new page puts back, until the
    /// view of the new page has loaded. So is what the older navigations that have not ended would put back, which have
    /// shown no page. A navigation whose page was shown after that of a newer one replaces that page, unless it was left.
    /// One whose page another has replaced on the screen takes no number for it.
    /// </summary>
    /// <param name="attempt">The navigation.</param>
    /// <param name="isLeft">Whether the navigation was superseded.</param>
    /// <param name="removesPage">
    /// Whether the page that was there is taken out, unlike the page of an item that a selector hides, which can still load.
    /// </param>
    /// <returns>
    /// <see langword="false"/> if the region keeps the page of another navigation: this one was left, or its page was
    /// replaced before it went on.
    /// </returns>
    public bool Succeed(Attempt attempt, bool isLeft, bool removesPage = true)
    {
        Attempt replaced;
        lock (gate)
        {
            var isNewest = attempt.Number > succeeded;
            if (isNewest)
            {
                succeeded = attempt.Number;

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
            if (attempt.Order < replacing || (!isNewest && isLeft)) return false;

            // Taken together with the number: a navigation on another thread can show its page before this one records it
            attempt.Page = ++shownPage;
            withdrawal = null;
            replaced = page;
            page = attempt;
        }

        // Outside of the lock, because whoever waited for the view goes on now
        if (removesPage) replaced.Removed.Cancel();
        return true;
    }

    /// <summary>
    /// Gets the number of the page of a navigation: the one that <see cref="Succeed"/> gave the page that the navigation
    /// showed, or for one that found its page shown already, the number of the page that the region records now.
    /// </summary>
    /// <param name="attempt">The navigation.</param>
    /// <returns>The number of the page.</returns>
    public long Record(Attempt attempt)
    {
        lock (gate)
        {
            return attempt.Page ??= shownPage;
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
    /// Tells whether the region does not show the page of the navigation any more, or will not show it. Once the region
    /// has recorded that page, any other page replaces it, also one of a navigation that started before, and so does
    /// emptying the region. Until then only a newer navigation or a takeover does (see <see cref="IsOvertaken"/>).
    /// </summary>
    /// <param name="attempt">The navigation.</param>
    /// <returns><see langword="true"/> if the region has something else instead of the page of the navigation.</returns>
    public bool IsPageLost(Attempt attempt)
    {
        lock (gate)
        {
            return attempt.Page is { } page ? page != shownPage : succeeded > attempt.Number;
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
            shownPage++;
            pending.Clear();
            withdrawal = null;
            putBackUnloaded = null;
            var replaced = page;
            page = new(succeeded, static () => { }, static () => { });
            return replaced;
        }
    }
}
