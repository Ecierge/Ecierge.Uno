namespace Ecierge.Uno.Navigation;

using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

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

    internal RouteNavigation(
        RouteNotifier notifier,
        Navigator root,
        RouteNotifier.RootState state,
        RouteNotifier.Overlap overlap,
        HistoryMode historyMode,
        long started,
        string description)
    {
        this.notifier = notifier;
        Root = root;
        State = state;
        Overlap = overlap;
        HistoryMode = historyMode;
        Started = started;
        Description = description;
    }

    internal Navigator Root { get; }

    internal RouteNotifier.RootState State { get; }

    /// <summary>Gets the navigations that this one overlaps.</summary>
    internal RouteNotifier.Overlap Overlap { get; }

    /// <summary>Gets what the navigation does to the history when it decides.</summary>
    internal HistoryMode HistoryMode { get; }

    /// <summary>Gets the time the navigation started at, as the time provider of the notifier counts it.</summary>
    internal long Started { get; }

    /// <summary>Gets the segment of the region that the navigation was started in, for the log.</summary>
    internal string Description { get; }


    /// <summary>Gets or sets whether the navigation has ended; guarded by the lock of the state.</summary>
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
    /// Marks the end of the navigation. When it is the outermost one, the history is updated and the change is
    /// announced on the thread of the user interface.
    /// </summary>
    /// <param name="response">The outcome of the navigation.</param>
    /// <returns>A task that completes when the change was announced.</returns>
    public ValueTask CompleteAsync(NavigationResponse response) => notifier.CompleteAsync(this, response);
}

internal class RouteNotifier : IRouteNotifier, IRouteUpdater
{
    // The navigations of a window that overlap: the history is updated and the change announced when the last one ends
    internal sealed class Overlap
    {
        /// <summary>The navigations that have started and not ended, oldest first; guarded by the lock of the state.</summary>
        public readonly List<RouteNavigation> Open = new();

        /// <summary>
        /// The navigation that decides what the overlapping navigations do to the history: the one that started first,
        /// also after it has ended, or the oldest of the others once it is abandoned as stale.
        /// </summary>
        public RouteNavigation? Owner;

        public bool HasDecisionFailed;
        public bool MustRecordShownRoute;
        public (NavigationResponse Response, HistoryMode HistoryMode)? Success;
        public readonly CancellationTokenSource Superseded = new();
    }

    // What the end of the navigations records and announces, read when the last one ended
    internal sealed record Publication(
        Overlap Overlap,
        NavigationResponse Response,
        HistoryMode HistoryMode,
        Routing.Route Route,
        Navigator Leaf);

    internal sealed class RootState
    {
        public Overlap Current = new();
        public readonly Queue<Publication> Pending = new();
    }

    private readonly ILogger logger;
    private readonly IOptions<NavigationOptions> options;
    private readonly TimeProvider timeProvider;
    private readonly ConditionalWeakTable<Navigator, RootState> states = new();

    public event EventHandler<RouteChangedEventArgs>? RouteChanged;

    public RouteNotifier(ILogger<RouteNotifier> logger, IOptions<NavigationOptions> options, TimeProvider? timeProvider = null)
    {
        this.logger = logger;
        this.options = options;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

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
            if (overlap.Open.Count == 0)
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
                open);
        }

        // A navigation that is no longer waited for does not decide for the others
        if (overlap.Owner is { IsAbandoned: true } && overlap.Open.Count > 0)
        {
            overlap.Owner = overlap.Open[0];
        }
    }

    internal void RecordShownRoute(RootState state, Overlap overlap)
    {
        lock (state)
        {
            overlap.MustRecordShownRoute = true;
        }
    }

    internal bool TryCommit(RootState state, Overlap overlap, Action change)
    {
        lock (state)
        {
            if (overlap != state.Current) return false;
            change();
            return true;
        }
    }

    internal async ValueTask CompleteAsync(RouteNavigation navigation, NavigationResponse response)
    {
        var root = navigation.Root;
        var state = navigation.State;
        var overlap = navigation.Overlap;
        // Read now: the publication can wait for the thread of the user interface while another navigation changes
        // the page
        var leaf = root.LeafNavigator;
        var route = leaf.Route;
        lock (state)
        {
            // An end that is reported twice is one end
            if (navigation.IsCompleted) return;
            navigation.IsCompleted = true;

            if (!navigation.IsAbandoned)
            {
                overlap.Open.Remove(navigation);
                if (overlap.Owner == navigation && !response.Success) overlap.HasDecisionFailed = true;
            }

            if (response.Success) overlap.Success = (response, navigation.HistoryMode);
            // Navigations that were superseded record and announce nothing
            if (overlap.Open.Count > 0 || overlap != state.Current) return;

            // Nobody waited for an abandoned navigation, so it has the last word for itself. A navigation that failed
            // decides nothing for the others either, such as a reset whose handler of the failure goes elsewhere
            var historyMode = navigation.IsAbandoned || overlap.HasDecisionFailed ? navigation.HistoryMode : overlap.Owner!.HistoryMode;
            // A page that was shown meanwhile is not lost when the one that ends last failed
            if (!response.Success && overlap.Success is { } success)
            {
                response = success.Response;
                if (overlap.HasDecisionFailed) historyMode = success.HistoryMode;
            }

            // What is recorded now is not recorded again by a navigation that was left out and ends later
            overlap.Success = null;
            if (historyMode == HistoryMode.Skip && overlap.MustRecordShownRoute) historyMode = HistoryMode.Push;
            state.Pending.Enqueue(new Publication(overlap, response, historyMode, route, leaf));
        }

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

    // Publishes the ones that wait, the oldest first. Whoever gets the thread of the user interface publishes them all,
    // so the history keeps the order in which the navigations ended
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
        if (response.Success && publication.HistoryMode != HistoryMode.Skip)
        {
            var route = publication.Route;
            if (!options.Value.DialogsInHistory) route = route.WithoutDialog();
            if (!route.Segments.IsEmpty)
            {
                root.Journal.Record(route, publication.HistoryMode);
            }
        }

        if (logger.IsEnabled(LogLevel.Trace))
        {
            logger.LogTrace("Route changed to {Route}, navigation {Success}", publication.Route.ToPath(), response.Success ? "succeeded" : "failed");
        }

        RouteChanged?.Invoke(this, new RouteChangedEventArgs(root.Region, publication.Leaf) { Response = response });
    }
}
