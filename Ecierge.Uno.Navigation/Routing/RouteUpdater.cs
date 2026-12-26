namespace Ecierge.Uno.Navigation;

using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

using Ecierge.Uno.Navigation.Navigators;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// Announces that the route of a window changed. It is raised once for a whole navigation of a route, however many
/// navigators took part in it, and after the history was updated. A navigation that was superseded is not announced.
/// </summary>
public interface IRouteNotifier
{
    /// <summary>
    /// Raised when the navigation of a route has ended.
    /// </summary>
    event EventHandler<RouteChangedEventArgs> RouteChanged;
}

/// <summary>
/// Follows the navigations of routes, so that the history is updated and the change is announced once for the
/// outermost of the navigations that overlap.
/// </summary>
internal interface IRouteUpdater
{
    /// <summary>
    /// Marks the start of the navigation of a route.
    /// </summary>
    /// <param name="navigator">The navigator that the navigation was started on.</param>
    /// <param name="historyMode">What the navigation does to the history, when it is the outermost one.</param>
    /// <param name="mode">How the navigation was started.</param>
    /// <param name="supersedes">
    /// Whether the navigations that have not ended are given up, as when the user goes back while a page loads.
    /// </param>
    /// <returns>The navigation, which has to be completed.</returns>
    RouteNavigation StartNavigation(Navigator navigator, HistoryMode historyMode, NavigationMode mode, bool supersedes = false);

    /// <summary>
    /// Records and announces the navigations that have ended and still wait for the thread of the user interface, so
    /// that what reads the history afterwards sees the pages that are shown.
    /// </summary>
    /// <param name="navigator">Any navigator of the window.</param>
    /// <returns>A task that completes when none waits.</returns>
    ValueTask PublishPendingAsync(Navigator navigator);
}

/// <summary>
/// A navigation of a route that is in progress.
/// </summary>
internal sealed class RouteNavigation
{
    private readonly RouteNotifier notifier;

    /// <summary>
    /// Creates a navigation that has started.
    /// </summary>
    /// <param name="notifier">The notifier that counts the navigations.</param>
    /// <param name="root">The root navigator of the window.</param>
    /// <param name="state">The navigations of the window.</param>
    /// <param name="overlap">The navigations that this one overlaps, with itself among them.</param>
    /// <param name="historyMode">What the navigation does to the history when it decides.</param>
    /// <param name="started">The time the navigation started at, as the time provider of the notifier counts.</param>
    /// <param name="description">The segment of the region that the navigation was started in, for the log.</param>
    internal RouteNavigation(
        RouteNotifier notifier,
        Navigator root,
        RouteNotifier.RootState state,
        RouteNotifier.Overlap overlap,
        HistoryMode historyMode,
        long started,
        string description
    )
    {
        this.notifier = notifier;
        Root = root;
        State = state;
        Overlap = overlap;
        HistoryMode = historyMode;
        Started = started;
        Description = description;
    }

    /// <summary>
    /// Gets the root navigator of the window.
    /// </summary>
    internal Navigator Root { get; }

    /// <summary>
    /// Gets the navigations of the window.
    /// </summary>
    internal RouteNotifier.RootState State { get; }

    /// <summary>
    /// Gets the navigations that this one overlaps.
    /// </summary>
    internal RouteNotifier.Overlap Overlap { get; }

    /// <summary>
    /// Gets what the navigation does to the history when it decides.
    /// </summary>
    internal HistoryMode HistoryMode { get; }

    /// <summary>
    /// Gets the time the navigation started at, as the time provider of the notifier counts it.
    /// </summary>
    internal long Started { get; }

    /// <summary>
    /// Gets the segment of the region that the navigation was started in, for the log.
    /// </summary>
    internal string Description { get; }


    /// <summary>
    /// Gets or sets whether the navigation has ended; guarded by the lock of the state.
    /// </summary>
    internal bool IsCompleted { get; set; }

    /// <summary>
    /// Gets or sets whether the notifier stopped waiting for the navigation because it was open for too long; guarded
    /// by the lock of the state.
    /// </summary>
    internal bool IsAbandoned { get; set; }

    /// <summary>
    /// Gets the token that is cancelled when the navigation is superseded: the user went back or forward in the history
    /// before it ended. A superseded navigation creates no more pages, and records and announces nothing.
    /// </summary>
    public CancellationToken Superseded => Overlap.Superseded.Token;

    /// <summary>
    /// Gets a value that tells whether the navigation was superseded.
    /// </summary>
    public bool IsSuperseded => Superseded.IsCancellationRequested;

    /// <summary>
    /// Makes the end of the navigations record the route that is shown, also when they would record nothing.
    /// </summary>
    public void RecordShownRoute() => notifier.RecordShownRoute(State, Overlap);

    /// <summary>
    /// Makes a change that only a navigation that was not superseded may make. No move can supersede the navigation
    /// while the change is made, so the change must not call code of others.
    /// </summary>
    /// <param name="change">The change.</param>
    /// <returns><see langword="false"/> if the navigation was superseded and the change was not made.</returns>
    public bool TryCommit(Action change) => notifier.TryCommit(State, Overlap, change);

    /// <summary>
    /// Reads what is shown now. The end of a navigation reads it before the listeners of the end run, because one of
    /// them can start another navigation, whose pages are not what the ended one showed.
    /// </summary>
    /// <returns>The route that is shown, the route of the page in it and the navigator of its innermost region.</returns>
    public ShownRoute ReadShown() => ShownRoute.Read(Root.LeafNavigator);

    /// <summary>
    /// Marks the end of the navigation. When it is the outermost one, the history is updated and the change is
    /// announced on the thread of the user interface.
    /// </summary>
    /// <param name="response">The outcome of the navigation.</param>
    /// <returns>A task that completes when the change was announced.</returns>
    public ValueTask CompleteAsync(NavigationResponse response) => CompleteAsync(response, ReadShown());

    /// <summary>
    /// Marks the end of the navigation, which showed what it read before. What it showed waits to be recorded before the
    /// listeners of the end hear of it, so that a page that one of them shows comes after it in the history, and one of
    /// them that goes back finds it there.
    /// </summary>
    /// <param name="response">The outcome of the navigation.</param>
    /// <param name="shown">What was shown when the navigation ended, read with <see cref="ReadShown"/>.</param>
    /// <param name="announceEnd">Tells the listeners of the end, or <see langword="null"/> if nobody is told.</param>
    /// <returns>A task that completes when the change was announced.</returns>
    public ValueTask CompleteAsync(NavigationResponse response, ShownRoute shown, Func<ValueTask>? announceEnd = null)
     => notifier.CompleteAsync(this, response, shown, announceEnd);
}

/// <summary>
/// What a navigation showed when it ended.
/// </summary>
/// <param name="Route">The whole route that was shown.</param>
/// <param name="Page">
/// The route up to the page, with the handles of the page: <paramref name="Route"/> without the open dialog.
/// </param>
/// <param name="Leaf">The navigator of the innermost region at that time.</param>
/// <param name="Creating">
/// The navigation that was creating the page below the open dialog at that time, as the page can open the dialog while it
/// is created, or <see langword="null"/> if the page was shown.
/// </param>
/// <param name="PageNumber">
/// The number of the page below the open dialog (see <see cref="Navigator.ShownPage"/>) when the page was shown.
/// </param>
internal readonly record struct ShownRoute(
    Routing.Route Route,
    Routing.Route Page,
    Navigator Leaf,
    NavigationAttempts.Attempt? Creating = null,
    long PageNumber = 0
)
{
    /// <summary>
    /// Reads what is shown now from the navigators.
    /// </summary>
    /// <param name="leaf">The navigator of the innermost region.</param>
    /// <returns>What is shown.</returns>
    public static ShownRoute Read(Navigator leaf)
     => DialogOf(leaf)?.Parent is { } below
        ? new(leaf.Route, ReadPage(leaf), leaf, below.CreatingAttempt, below.ShownPage)
        : new(leaf.Route, ReadPage(leaf), leaf);

    /// <summary>
    /// Reads the route of the page below the open dialog from the navigator of that page. The route of the dialog has one
    /// value for a name, so it does not carry the handle of the page when the dialog uses the name for another value.
    /// </summary>
    private static Routing.Route ReadPage(Navigator leaf)
    {
        var page = leaf.Route.WithoutDialog();
        // The page can have changed below the dialog, and then the route of the dialog tells which page it is over
        return DialogOf(leaf)?.Parent?.Route is { } below && below.IsSameLocationAs(page) ? below : page;
    }

    /// <summary>
    /// Gets the navigator of the dialog that a region is in, which is the region itself when it is that of the dialog.
    /// </summary>
    /// <param name="region">The navigator of the region.</param>
    /// <returns>The navigator, or <see langword="null"/> if the region is not in a dialog.</returns>
    private static Navigator? DialogOf(Navigator region)
    {
        var current = region;
        while (current is not (null or IDialogNavigator)) current = current.Parent;
        return current;
    }

    /// <summary>
    /// Gets what is left of it after a navigation that ended later has failed. When the dialog was closed since, that is the
    /// page below it with what its region shows now, which the page can have attached and filled under the dialog, unless
    /// the page was taken back because its view was not loaded. The page that opened the dialog while it was created can
    /// have failed too, and then a dialog that did not close is over the page that was shown before.
    /// </summary>
    /// <returns>
    /// The same when the dialog is still open over its page or none was, or <see langword="null"/> if nothing is left.
    /// </returns>
    public ShownRoute? AfterFailure()
    {
        if (DialogOf(Leaf) is not { Parent: { } below } dialog) return this;

        var isOpen = ReferenceEquals(below.ChildNavigator, dialog);
        // A page that was being created has got its number if it was shown
        var number = Creating is null ? PageNumber : Creating.Page;
        var hasNoPage = number is { } page ? below.IsTakenBack(page) : Creating is { IsAbandoned: true };
        if (hasNoPage) return isOpen ? Read(dialog.LeafNavigator) : null;
        if (isOpen) return this;

        // Another page there is one of the navigation that failed
        return below.Route.IsSameLocationAs(Page) ? Read(below.LeafNavigator) : new(Page, Page, below);
    }
}

/// <summary>
/// Counts the navigations of every window that overlap. When the last one of them ends, it updates the history of the
/// window and announces the change, once for all of them.
/// </summary>
internal class RouteNotifier : IRouteNotifier, IRouteUpdater
{
    /// <summary>
    /// The navigations of a window that overlap: the history is updated and the change is announced when the last one
    /// ends. Read and changed under the lock of its <see cref="RootState"/>.
    /// </summary>
    internal sealed class Overlap
    {
        /// <summary>
        /// The navigations that have started and not ended, oldest first; guarded by the lock of the state.
        /// </summary>
        public readonly List<RouteNavigation> Open = new();

        /// <summary>
        /// The navigation that decides what the overlapping navigations do to the history: the one that started first,
        /// also after it has ended, or the oldest of the others once it is abandoned as stale. It is
        /// <see langword="null"/> once what they did is recorded, so that the next navigation that starts decides.
        /// </summary>
        public RouteNavigation? Owner;

        /// <summary>
        /// Whether the navigation that started first failed, so that its mode decides nothing for the others.
        /// </summary>
        public bool HasDecisionFailed;

        /// <summary>
        /// Whether the route that is shown is recorded also when the navigations would record nothing.
        /// </summary>
        public bool MustRecordShownRoute;

        /// <summary>
        /// The last navigation that succeeded. It is published when the one that ends last fails, because its page is
        /// the one that is shown then.
        /// </summary>
        public (NavigationResponse Response, HistoryMode HistoryMode, ShownRoute Shown)? Success;

        /// <summary>
        /// Cancelled when the user goes back or forward in the history, which gives up the navigations that have not
        /// ended.
        /// </summary>
        public readonly CancellationTokenSource Superseded = new();
    }

    /// <summary>
    /// What the end of the navigations records and announces, read when the last one ended.
    /// </summary>
    /// <param name="Overlap">The navigations that have ended.</param>
    /// <param name="Response">The response that is announced.</param>
    /// <param name="HistoryMode">What happens to the history.</param>
    /// <param name="Shown">What was shown when the last one ended.</param>
    internal sealed record Publication(Overlap Overlap, NavigationResponse Response, HistoryMode HistoryMode, ShownRoute Shown);

    /// <summary>
    /// The navigations of one window. The object is the lock of its fields and of the overlaps in it.
    /// </summary>
    internal sealed class RootState
    {
        /// <summary>
        /// The navigations that overlap now. Going back or forward in the history starts new ones, and the old ones
        /// record and announce nothing any more.
        /// </summary>
        public Overlap Current = new();

        /// <summary>
        /// What has ended and waits for the thread of the user interface to be recorded and announced, the oldest
        /// first.
        /// </summary>
        public readonly Queue<Publication> Pending = new();
    }

    private readonly ILogger logger;
    private readonly IOptions<NavigationOptions> options;
    private readonly TimeProvider timeProvider;
    private readonly ConditionalWeakTable<Navigator, RootState> states = new();

    /// <inheritdoc />
    public event EventHandler<RouteChangedEventArgs>? RouteChanged;

    /// <summary>
    /// Creates the notifier of an application.
    /// </summary>
    /// <param name="logger">Gets the failures of the listeners and the trace of the routes.</param>
    /// <param name="options">
    /// The options of the navigation, which say whether dialogs are kept in the history and how long a navigation may
    /// stay open.
    /// </param>
    /// <param name="timeProvider">Measures how long a navigation is open; the system clock if it is not given.</param>
    public RouteNotifier(ILogger<RouteNotifier> logger, IOptions<NavigationOptions> options, TimeProvider? timeProvider = null)
    {
        this.logger = logger;
        this.options = options;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public RouteNavigation StartNavigation(Navigator navigator, HistoryMode historyMode, NavigationMode mode, bool supersedes = false)
    {
        var root = navigator.RootNavigator;
        var state = states.GetValue(root, _ => new RootState());
        var started = timeProvider.GetTimestamp();
        Overlap? superseded = null;
        RouteNavigation navigation;
        lock (state)
        {
            AbandonStale(state.Current, started);

            // Also when none is under way: one that has ended may still wait to be recorded, and one that is no longer
            // waited for must not show a page after the user moved
            if (supersedes)
            {
                superseded = state.Current;
                state.Current = new Overlap();
            }

            // Navigations can overlap: a page may start another one while it is created, and a command may start one
            // from any thread. The outermost one decides what happens to the history.
            var overlap = state.Current;
            navigation = new RouteNavigation(this, root, state, overlap, historyMode, started, navigator.Region.Segment.Name);
            // A navigation that has ended and waited for one that became stale is not recorded yet, so it still decides
            if (overlap.Open.Count == 0 && overlap.Owner is null or { IsAbandoned: true })
            {
                overlap.Owner = navigation;
                overlap.HasDecisionFailed = false;
                overlap.MustRecordShownRoute = false;
            }

            overlap.Open.Add(navigation);
        }

        // Outside of the lock, because whoever follows the token runs now. A failure of one of them must not stop this
        // navigation, which is counted already and has to be completed
        try
        {
            superseded?.Superseded.Cancel();
        }
        catch (AggregateException ex)
        {
            logger.LogError(ex, "Failed to give up the navigations under way");
        }

        return navigation;
    }

    /// <summary>
    /// Stops waiting for the navigations that have been open for longer than the options allow. A navigation that
    /// never ends, whatever the reason, would otherwise hold back the history and the announcements of every route
    /// after it for ever.
    /// </summary>
    private void AbandonStale(Overlap overlap, long now)
    {
        var timeout = options.Value.StaleNavigationTimeout;
        if (timeout == Timeout.InfiniteTimeSpan || overlap.Open.Count == 0) return;

        for (var index = overlap.Open.Count - 1; index >= 0; index--)
        {
            var navigation = overlap.Open[index];
            var open = timeProvider.GetElapsedTime(navigation.Started, now);
            if (open <= timeout) continue;

            navigation.IsAbandoned = true;
            overlap.Open.RemoveAt(index);
            logger.LogWarning(
                "The navigation started in the region '{Region}' has been open for {Open}, so the history and the announcements of the routes after it no longer wait for it",
                navigation.Description,
                open
            );
        }

        // A navigation that is no longer waited for does not decide for the others
        if (overlap.Owner is { IsAbandoned: true } && overlap.Open.Count > 0)
        {
            overlap.Owner = overlap.Open[0];
        }
    }

    /// <summary>
    /// Makes the end of the navigations record the route that is shown, also when they would record nothing.
    /// </summary>
    /// <param name="state">The navigations of the window.</param>
    /// <param name="overlap">The navigations that overlap.</param>
    internal void RecordShownRoute(RootState state, Overlap overlap)
    {
        lock (state)
        {
            overlap.MustRecordShownRoute = true;
        }
    }

    /// <summary>
    /// Makes a change, unless a move in the history has given the navigations up. No move can start while the change is
    /// made.
    /// </summary>
    /// <param name="state">The navigations of the window.</param>
    /// <param name="overlap">The navigations that overlap.</param>
    /// <param name="change">The change, which must not call code of others.</param>
    /// <returns><see langword="false"/> if the change was not made.</returns>
    internal bool TryCommit(RootState state, Overlap overlap, Action change)
    {
        lock (state)
        {
            if (overlap != state.Current) return false;
            change();
            return true;
        }
    }

    /// <summary>
    /// Marks the end of a navigation. The end of the last one of those that overlap updates the history and announces
    /// the change on the thread of the user interface.
    /// </summary>
    /// <param name="navigation">The navigation that has ended.</param>
    /// <param name="response">The outcome of the navigation.</param>
    /// <param name="shown">What the navigation showed when it ended.</param>
    /// <param name="announceEnd">Tells the listeners of the end, or <see langword="null"/> if nobody is told.</param>
    internal async ValueTask CompleteAsync(
        RouteNavigation navigation,
        NavigationResponse response,
        ShownRoute shown,
        Func<ValueTask>? announceEnd
    )
    {
        var root = navigation.Root;
        var state = navigation.State;
        // Queued before the listeners of the end run: what one of them shows ends after this navigation, and one of them
        // that goes back records what waits first
        var isQueued = TryQueuePublication(navigation, response, shown);
        try
        {
            if (announceEnd is not null) await announceEnd();
        }
        finally
        {
            if (isQueued)
            {
                try
                {
                    await root.Dispatcher.EnqueueAsync(() => PublishPending(root, state));
                }
                catch (Exception ex)
                {
                    // Whoever listens to the change must not break the navigation that has already happened
                    logger.LogError(ex, "Failed to announce the change of the route");
                }
            }
        }
    }

    /// <summary>
    /// Ends a navigation and, when it is the last one of those that overlap, queues what has to be recorded and
    /// announced.
    /// </summary>
    /// <returns><see langword="true"/> if something was queued.</returns>
    private bool TryQueuePublication(RouteNavigation navigation, NavigationResponse response, ShownRoute shown)
    {
        var state = navigation.State;
        var overlap = navigation.Overlap;
        // What is shown was read when the steps ended: the publication can wait for the thread of the user interface
        // while another navigation changes the page
        lock (state)
        {
            // An end that is reported twice is one end
            if (navigation.IsCompleted) return false;
            navigation.IsCompleted = true;

            if (!navigation.IsAbandoned)
            {
                overlap.Open.Remove(navigation);
                if (overlap.Owner == navigation && !response.Success) overlap.HasDecisionFailed = true;
            }

            // Kept for the case that the one that ends last fails: what is shown then is the page of this one, so its
            // response, route and effect on the history are published instead
            if (response.Success) overlap.Success = (response, navigation.HistoryMode, shown);
            // Navigations that were superseded record and announce nothing
            if (overlap.Open.Count > 0 || overlap != state.Current) return false;

            // Nobody waited for an abandoned navigation, so it has the last word for itself. A navigation that failed
            // decides nothing for the others either, such as a reset whose handler of the failure goes elsewhere
            var historyMode = navigation.IsAbandoned || overlap.HasDecisionFailed ? navigation.HistoryMode : overlap.Owner!.HistoryMode;
            // A page that was shown meanwhile is not lost when the one that ends last failed. That one can have closed the
            // dialog that was opened meanwhile, or the dialog can have lost the page that opened it
            if (!response.Success && overlap.Success is { } success && success.Shown.AfterFailure() is { } left)
            {
                shown = left;
                response = ReferenceEquals(left.Route, success.Shown.Route) ? success.Response : success.Response with { Route = left.Route };
                if (overlap.HasDecisionFailed) historyMode = success.HistoryMode;
            }

            // What is recorded now is not recorded again by a navigation that was left out and ends later, and decides
            // nothing for the navigations that start later
            overlap.Success = null;
            overlap.Owner = null;
            // The order is for this publication only: a navigation that was left out and ends later must not use it again
            if (historyMode == HistoryMode.Skip && overlap.MustRecordShownRoute) historyMode = HistoryMode.Push;
            overlap.MustRecordShownRoute = false;
            state.Pending.Enqueue(new Publication(overlap, response, historyMode, shown));
            return true;
        }
    }

    /// <inheritdoc />
    public ValueTask PublishPendingAsync(Navigator navigator)
    {
        var root = navigator.RootNavigator;
        if (!states.TryGetValue(root, out var state)) return default;
        lock (state)
        {
            if (state.Pending.Count == 0) return default;
        }

        return root.Dispatcher.EnqueueAsync(() => PublishPending(root, state));
    }

    /// <summary>
    /// Publishes the ones that wait, the oldest first. Whoever gets the thread of the user interface publishes them
    /// all, so the history keeps the order in which the navigations ended.
    /// </summary>
    private void PublishPending(Navigator root, RootState state)
    {
        while (true)
        {
            Publication? publication;
            lock (state)
            {
                if (!state.Pending.TryDequeue(out publication)) return;
                // A move in the history gave it up while it waited
                if (publication.Overlap != state.Current) continue;
            }

            try
            {
                Publish(root, publication);
            }
            catch (Exception ex)
            {
                // Whoever listens to the change must not break the navigation that has already happened
                logger.LogError(ex, "Failed to announce the change of the route");
            }
        }
    }

    private void Publish(Navigator root, Publication publication)
    {
        var response = publication.Response;
        var shown = publication.Shown;
        if (response.Success && publication.HistoryMode != HistoryMode.Skip)
        {
            var route = options.Value.DialogsInHistory ? shown.Route : shown.Page;
            if (!route.Segments.IsEmpty) root.Journal.RecordShown(route, publication.HistoryMode, shown.Page);
            // No page is left to be the only entry, as after a dialog that was shown over no page
            else if (publication.HistoryMode == HistoryMode.Reset) root.Journal.Clear();
        }

        if (logger.IsEnabled(LogLevel.Trace))
        {
            logger.LogTrace("Route changed to {Route}, navigation {Success}", shown.Route.ToPath(), response.Success ? "succeeded" : "failed");
        }

        RouteChanged?.Invoke(this, new RouteChangedEventArgs(root.Region, shown.Leaf) { Response = response });
    }
}
