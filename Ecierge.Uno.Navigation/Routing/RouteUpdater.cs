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

    internal RouteNavigation(
        RouteNotifier notifier,
        Navigator root,
        RouteNotifier.RootState state,
        RouteNotifier.Overlap overlap,
        HistoryMode historyMode,
        bool decides)
    {
        this.notifier = notifier;
        this.root = root;
        this.state = state;
        this.overlap = overlap;
        HistoryMode = historyMode;
        Decides = decides;
    }

    /// <summary>Gets what the navigation does to the history when it decides.</summary>
    internal HistoryMode HistoryMode { get; }

    /// <summary>Gets whether the navigation decides for the ones that overlap it: it started first.</summary>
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
    /// Marks the end of the navigation. When it is the outermost one, the history is updated and the change is
    /// announced on the thread of the user interface.
    /// </summary>
    /// <param name="response">The outcome of the navigation.</param>
    /// <returns>A task that completes when the change was announced.</returns>
    public ValueTask CompleteAsync(NavigationResponse response) => notifier.CompleteAsync(this, root, state, overlap, response);
}

internal class RouteNotifier : IRouteNotifier, IRouteUpdater
{
    // The navigations of a window that overlap: the history is updated and the change announced when the last one ends
    internal sealed class Overlap
    {
        public int Depth;
        public HistoryMode HistoryMode;
        public bool HasDecisionFailed;
        public bool MustRecordShownRoute;
        public readonly CancellationTokenSource Superseded = new();
    }

    internal sealed class RootState
    {
        public Overlap Current = new();
    }

    private readonly ILogger logger;
    private readonly IOptions<NavigationOptions> options;
    private readonly ConditionalWeakTable<Navigator, RootState> states = new();

    public event EventHandler<RouteChangedEventArgs>? RouteChanged;

    public RouteNotifier(ILogger<RouteNotifier> logger, IOptions<NavigationOptions> options)
    {
        this.logger = logger;
        this.options = options;
    }

    public RouteNavigation StartNavigation(Navigator navigator, HistoryMode historyMode, NavigationMode mode, bool supersedes = false)
    {
        var root = navigator.RootNavigator;
        var state = states.GetValue(root, _ => new RootState());
        Overlap overlap;
        Overlap? superseded = null;
        bool decides;
        lock (state)
        {
            if (supersedes && state.Current.Depth > 0)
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
            }
        }

        // Outside of the lock, because whoever follows the token runs now
        superseded?.Superseded.Cancel();
        return new RouteNavigation(this, root, state, overlap, historyMode, decides);
    }

    internal void RecordShownRoute(RootState state, Overlap overlap)
    {
        lock (state)
        {
            overlap.MustRecordShownRoute = true;
        }
    }

    internal async ValueTask CompleteAsync(RouteNavigation navigation, Navigator root, RootState state, Overlap overlap, NavigationResponse response)
    {
        HistoryMode historyMode;
        lock (state)
        {
            if (navigation.Decides && !response.Success) overlap.HasDecisionFailed = true;
            // Navigations that were superseded record and announce nothing
            if (--overlap.Depth > 0 || overlap != state.Current) return;

            // A navigation that failed decides nothing for the others, such as a reset whose handler of the failure
            // goes elsewhere: the one that ends last decides for itself then
            historyMode = overlap.HasDecisionFailed ? navigation.HistoryMode : overlap.HistoryMode;
            if (historyMode == HistoryMode.Skip && overlap.MustRecordShownRoute) historyMode = HistoryMode.Push;
        }

        try
        {
            await root.Dispatcher.EnqueueAsync(() => Publish(root, response, historyMode));
        }
        catch (Exception ex)
        {
            // Whoever listens to the change must not break the navigation that has already happened
            logger.LogError(ex, "Failed to announce the change of the route");
        }
    }

    private void Publish(Navigator root, NavigationResponse response, HistoryMode historyMode)
    {
        if (response.Success && historyMode != HistoryMode.Skip)
        {
            var route = root.ActualRoute;
            if (!options.Value.DialogsInHistory) route = route.WithoutDialog();
            if (!route.Segments.IsEmpty)
            {
                root.Journal.Record(route, historyMode);
            }
        }

        if (logger.IsEnabled(LogLevel.Trace))
        {
            logger.LogTrace("Route changed to {Route}, navigation {Success}", root.ActualRoute.ToPath(), response.Success ? "succeeded" : "failed");
        }

        RouteChanged?.Invoke(this, new RouteChangedEventArgs(root.Region, root.LeafNavigator) { Response = response });
    }
}
