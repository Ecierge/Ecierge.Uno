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
    private readonly Navigator root;
    private readonly RouteNotifier.RootState state;
    private readonly RouteNotifier.Overlap overlap;

    /// <summary>
    /// Creates a navigation that has started.
    /// </summary>
    /// <param name="notifier">The notifier that counts the navigations.</param>
    /// <param name="root">The root navigator of the window.</param>
    /// <param name="state">The navigations of the window.</param>
    /// <param name="overlap">The navigations that this one overlaps, with itself among them.</param>
    /// <param name="historyMode">What the navigation does to the history when it decides.</param>
    /// <param name="decides">Whether the navigation decides for the ones that overlap it.</param>
    internal RouteNavigation(
        RouteNotifier notifier,
        Navigator root,
        RouteNotifier.RootState state,
        RouteNotifier.Overlap overlap,
        HistoryMode historyMode,
        bool decides
    )
    {
        this.notifier = notifier;
        this.root = root;
        this.state = state;
        this.overlap = overlap;
        HistoryMode = historyMode;
        Decides = decides;
    }

    /// <summary>
    /// Gets what the navigation does to the history when it decides.
    /// </summary>
    internal HistoryMode HistoryMode { get; }

    /// <summary>
    /// Gets whether the navigation decides for the ones that overlap it: it started first.
    /// </summary>
    internal bool Decides { get; }

    /// <summary>
    /// Gets the token that is cancelled when the navigation is superseded: the user went back or forward in the history
    /// before it ended. A superseded navigation creates no more pages, and records and announces nothing.
    /// </summary>
    public CancellationToken Superseded => overlap.Superseded.Token;

    /// <summary>
    /// Gets a value that tells whether the navigation was superseded.
    /// </summary>
    public bool IsSuperseded => Superseded.IsCancellationRequested;

    /// <summary>
    /// Makes the end of the navigations record the route that is shown, also when they would record nothing.
    /// </summary>
    public void RecordShownRoute() => notifier.RecordShownRoute(state, overlap);

    /// <summary>
    /// Makes a change that only a navigation that was not superseded may make. No move can supersede the navigation
    /// while the change is made, so the change must not call code of others.
    /// </summary>
    /// <param name="change">The change.</param>
    /// <returns><see langword="false"/> if the navigation was superseded and the change was not made.</returns>
    public bool TryCommit(Action change) => notifier.TryCommit(state, overlap, change);

    /// <summary>
    /// Reads what is shown now. The end of a navigation reads it before the listeners of the end run, because one of
    /// them can start another navigation, whose pages are not what the ended one showed.
    /// </summary>
    /// <returns>The route that is shown, the route of the page in it and the navigator of its innermost region.</returns>
    public ShownRoute ReadShown()
    {
        var leaf = root.LeafNavigator;
        return new ShownRoute(leaf.Route, ReadPage(leaf), leaf);
    }

    /// <summary>
    /// Reads the route of the page below the open dialog from the navigator of that page. The route of the dialog has one
    /// value for a name, so it does not carry the handle of the page when the dialog uses the name for another value.
    /// </summary>
    private static Routing.Route ReadPage(Navigator leaf)
    {
        var page = leaf.Route.WithoutDialog();
        var dialog = leaf;
        while (dialog is not null && dialog is not IDialogNavigator) dialog = dialog.Parent;
        // The page can have changed below the dialog, and then the route of the dialog tells which page it is over
        return dialog?.Parent?.Route is { } below && below.IsSameLocationAs(page) ? below : page;
    }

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
     => notifier.CompleteAsync(this, root, state, overlap, response, shown, announceEnd);
}

/// <summary>
/// What a navigation showed when it ended.
/// </summary>
/// <param name="Route">The whole route that was shown.</param>
/// <param name="Page">
/// The route up to the page, with the handles of the page: <paramref name="Route"/> without the open dialog.
/// </param>
/// <param name="Leaf">The navigator of the innermost region at that time.</param>
internal readonly record struct ShownRoute(Routing.Route Route, Routing.Route Page, Navigator Leaf);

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
        /// The number of the navigations that have not ended.
        /// </summary>
        public int Depth;

        /// <summary>
        /// What the navigations do to the history: the mode of the one that started first.
        /// </summary>
        public HistoryMode HistoryMode;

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
    private readonly ConditionalWeakTable<Navigator, RootState> states = new();

    /// <inheritdoc />
    public event EventHandler<RouteChangedEventArgs>? RouteChanged;

    /// <summary>
    /// Creates the notifier of an application.
    /// </summary>
    /// <param name="logger">Gets the failures of the listeners and the trace of the routes.</param>
    /// <param name="options">The options of the navigation, which say whether dialogs are kept in the history.</param>
    public RouteNotifier(ILogger<RouteNotifier> logger, IOptions<NavigationOptions> options)
    {
        this.logger = logger;
        this.options = options;
    }

    /// <inheritdoc />
    public RouteNavigation StartNavigation(Navigator navigator, HistoryMode historyMode, NavigationMode mode, bool supersedes = false)
    {
        var root = navigator.RootNavigator;
        var state = states.GetValue(root, _ => new RootState());
        Overlap overlap;
        Overlap? superseded = null;
        bool decides;
        lock (state)
        {
            // Also when none is under way: one that has ended may still wait to be recorded
            if (supersedes)
            {
                superseded = state.Current;
                state.Current = new Overlap();
            }

            // Navigations can overlap: a page may start another one while it is created, and a command may start one
            // from any thread. The outermost one decides what happens to the history.
            overlap = state.Current;
            decides = overlap.Depth++ == 0;
            if (decides)
            {
                overlap.HistoryMode = historyMode;
                overlap.HasDecisionFailed = false;
                overlap.MustRecordShownRoute = false;
                overlap.Success = null;
            }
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

        return new RouteNavigation(this, root, state, overlap, historyMode, decides);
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
    /// <param name="root">The root navigator of the window.</param>
    /// <param name="state">The navigations of the window.</param>
    /// <param name="overlap">The navigations that overlap.</param>
    /// <param name="response">The outcome of the navigation.</param>
    /// <param name="shown">What the navigation showed when it ended.</param>
    /// <param name="announceEnd">Tells the listeners of the end, or <see langword="null"/> if nobody is told.</param>
    internal async ValueTask CompleteAsync(
        RouteNavigation navigation,
        Navigator root,
        RootState state,
        Overlap overlap,
        NavigationResponse response,
        ShownRoute shown,
        Func<ValueTask>? announceEnd
    )
    {
        // Queued before the listeners of the end run: what one of them shows ends after this navigation, and one of them
        // that goes back records what waits first
        var isQueued = TryQueuePublication(navigation, state, overlap, response, shown);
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
    private bool TryQueuePublication(
        RouteNavigation navigation,
        RootState state,
        Overlap overlap,
        NavigationResponse response,
        ShownRoute shown
    )
    {
        // What is shown was read when the steps ended: the publication can wait for the thread of the user interface
        // while another navigation changes the page
        lock (state)
        {
            if (navigation.Decides && !response.Success) overlap.HasDecisionFailed = true;
            // Kept for the case that the one that ends last fails: what is shown then is the page of this one, so its
            // response, route and effect on the history are published instead
            if (response.Success) overlap.Success = (response, navigation.HistoryMode, shown);
            // Navigations that were superseded record and announce nothing
            if (--overlap.Depth > 0 || overlap != state.Current) return false;

            // A navigation that failed decides nothing for the others, such as a reset that fails while another
            // navigation is under way: the one that ends last decides for itself then
            var historyMode = overlap.HasDecisionFailed ? navigation.HistoryMode : overlap.HistoryMode;
            // A page that was shown meanwhile is not lost when the one that ends last failed
            if (!response.Success && overlap.Success is { } success)
            {
                response = success.Response;
                shown = success.Shown;
                if (overlap.HasDecisionFailed) historyMode = success.HistoryMode;
            }

            if (historyMode == HistoryMode.Skip && overlap.MustRecordShownRoute) historyMode = HistoryMode.Push;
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
