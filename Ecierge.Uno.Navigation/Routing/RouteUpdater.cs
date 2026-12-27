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
    /// <param name="destination">
    /// The entry of the history that the navigation goes to, or <see langword="null"/> if it is no move in the history.
    /// </param>
    /// <returns>The navigation, which has to be completed.</returns>
    RouteNavigation StartNavigation(
        Navigator navigator,
        HistoryMode historyMode,
        NavigationMode mode,
        bool supersedes = false,
        JournalEntry? destination = null
    );

    /// <summary>
    /// Records and announces the navigations that have ended and still wait for the thread of the user interface, so
    /// that what reads the history afterwards sees the pages that are shown.
    /// </summary>
    /// <param name="navigator">Any navigator of the window.</param>
    /// <param name="isOpenIncluded">
    /// Whether a page that was shown while an older navigation is still under way is recorded too, instead of waiting
    /// for the end of that one.
    /// </param>
    /// <returns>A task that completes when none waits.</returns>
    ValueTask PublishPendingAsync(Navigator navigator, bool isOpenIncluded = false);

    /// <summary>
    /// Gets the entry that the move in the history that is under way goes to. The next move is counted from it, so that
    /// going back twice goes back by two entries, however long the first page takes.
    /// </summary>
    /// <param name="navigator">Any navigator of the window.</param>
    /// <returns>
    /// The entry, or <see langword="null"/> if no move is under way or another page was recorded since it started.
    /// </returns>
    JournalEntry? DestinationOf(Navigator navigator);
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
    /// <param name="order">The number of the navigation in the window; a later one has a greater one.</param>
    /// <param name="started">The time the navigation started at, as the time provider of the notifier counts.</param>
    /// <param name="description">The segment of the region that the navigation was started in, for the log.</param>
    internal RouteNavigation(
        RouteNotifier notifier,
        Navigator root,
        RouteNotifier.RootState state,
        RouteNotifier.Overlap overlap,
        HistoryMode historyMode,
        long order,
        long started,
        string description
    )
    {
        this.notifier = notifier;
        Order = order;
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
    /// Gets the number of the navigation in the window. A navigation that started later has a greater one.
    /// </summary>
    internal long Order { get; }

    /// <summary>
    /// Gets a value that tells whether another navigation of the window is under way or has shown a page that waits to be
    /// recorded, so that what this one left on the screen is not what the history gets.
    /// </summary>
    internal bool IsFollowed => notifier.IsFollowed(this);

    /// <summary>
    /// Gets the time the navigation started at, as the time provider of the notifier counts it.
    /// </summary>
    internal long Started { get; }

    /// <summary>
    /// Gets the segment of the region that the navigation was started in, for the log.
    /// </summary>
    internal string Description { get; }

    /// <summary>
    /// Gets or sets whether one of the steps of the navigation has shown its page. A navigation that fails after that can
    /// leave the page on the screen.
    /// </summary>
    internal bool HasShownStep { get; set; }

    /// <summary>
    /// Gets or sets the response for the exception that a step of the navigation has thrown, which knows the page that failed
    /// and how to try again; <see langword="null"/> if none has.
    /// </summary>
    internal NavigationFailedResponse? ThrownStep { get; set; }

    /// <summary>
    /// Gets the route of what the navigation left on the screen although it failed, because its first pages were shown
    /// before a later one failed; <see langword="null"/> if it did not fail or left everything as it was. The history has
    /// an entry for it, so that it stays in step with the screen.
    /// </summary>
    internal Routing.Route? ShownPart { get; private set; }

    /// <summary>
    /// Finds out what the navigation, which has failed, left on the screen.
    /// </summary>
    /// <param name="before">The route that was shown before the navigation.</param>
    /// <param name="shown">The route that is shown now.</param>
    internal void SetShownPart(Routing.Route before, Routing.Route shown)
    {
        // Closing the dialogs over the page changes no page
        if (HasShownStep && !shown.IsSameLocationAs(before) && !shown.IsSameLocationAs(before.WithoutDialog())) ShownPart = shown;
    }

    /// <summary>
    /// Gets what a repeat of the navigation does to the history: the page that it opens takes the place of the entry of
    /// the part that was shown, while that entry is the current one.
    /// </summary>
    /// <param name="mode">What the navigation was to do.</param>
    /// <returns>What the repeat does.</returns>
    internal HistoryMode ModeOfRetry(HistoryMode mode)
     => mode == HistoryMode.Push
        && ShownPart is { } part
        && Root.Journal.Current?.Route is { } current
        && (current.IsSameLocationAs(part) || current.IsSameLocationAs(part.WithoutDialog()))
            ? HistoryMode.Replace
            : mode;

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
    /// Tells the listeners of the history that the navigation has moved the position in it. One that throws does not fail
    /// the navigation, whose page is shown.
    /// </summary>
    /// <param name="change">The move, or <see langword="null"/> if the position stayed.</param>
    public void AnnounceMove(JournalChangedEventArgs? change) => notifier.AnnounceHistory(Root, change is null ? [] : [change]);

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
        /// What the navigation that decides had shown when it ended, or <see langword="null"/> while it is under way.
        /// </summary>
        public Routing.Route? OwnerShown;

        /// <summary>
        /// Whether the navigation that started first failed, so that its mode decides nothing for the others.
        /// </summary>
        public bool HasDecisionFailed;

        /// <summary>
        /// Whether one of the navigations cleared the history and succeeded. Nothing from before it is left then,
        /// whichever of the navigations decides and whichever ends last.
        /// </summary>
        public bool IsReset;

        /// <summary>
        /// The entry that the move in the history goes to while it is under way.
        /// </summary>
        public JournalEntry? Destination;

        /// <summary>
        /// Whether the route that is shown is recorded also when the navigations would record nothing.
        /// </summary>
        public bool MustRecordShownRoute;

        /// <summary>
        /// The last navigation that showed its page, or a part of its pages before it failed. It is published when the one
        /// that ends last shows nothing, because its page is the one that is shown then.
        /// </summary>
        public (NavigationResponse Response, HistoryMode HistoryMode, ShownRoute Shown)? LastShown;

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
    internal sealed record Publication(Overlap Overlap, NavigationResponse Response, HistoryMode HistoryMode, ShownRoute Shown)
    {
        /// <summary>
        /// Gets what listeners of the history have to be told, once the publication is recorded.
        /// </summary>
        public IReadOnlyCollection<JournalChangedEventArgs> Changes { get; init; } = [];
    }

    /// <summary>
    /// The navigations of one window. The object is the lock of its fields and of the overlaps in it.
    /// </summary>
    internal sealed class RootState
    {
        /// <summary>
        /// The number of the navigations that have started in the window.
        /// </summary>
        public long Started;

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
    public RouteNavigation StartNavigation(
        Navigator navigator,
        HistoryMode historyMode,
        NavigationMode mode,
        bool supersedes = false,
        JournalEntry? destination = null
    )
    {
        var root = navigator.RootNavigator;
        var state = states.GetValue(root, _ => new RootState());
        var started = timeProvider.GetTimestamp();
        Overlap? superseded = null;
        RouteNavigation navigation;
        lock (state)
        {
            AbandonStale(state.Current, started);
            // Nobody waits for the navigation that held back the page that was shown meanwhile. The page is recorded
            // before the one of this navigation, as it was shown before it
            if (state.Current.Open.Count == 0) QueueShown(state);

            // Also when none is under way: one that has ended may still wait to be recorded, and one that is no longer
            // waited for must not show a page after the user moved
            if (supersedes)
            {
                superseded = state.Current;
                state.Current = new Overlap { Destination = destination };
            }

            // Navigations can overlap: a page may start another one while it is created, and a command may start one
            // from any thread. The outermost one decides what happens to the history.
            var overlap = state.Current;
            navigation = new RouteNavigation(this, root, state, overlap, historyMode, ++state.Started, started, navigator.Region.Segment.Name);
            // A navigation that has ended and waited for one that became stale is not recorded yet, so it still decides
            if (overlap.Open.Count == 0 && overlap.Owner is null or { IsAbandoned: true })
            {
                overlap.Owner = navigation;
                overlap.OwnerShown = null;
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
        if (overlap.Owner is { IsAbandoned: true } && overlap.Open.Count > 0) PassDecisionToOldestOpen(overlap);
    }

    /// <summary>
    /// Makes the oldest navigation that is still under way decide what happens to the history, or the next one that
    /// starts when none is under way. Called with the lock of the state held.
    /// </summary>
    private static void PassDecisionToOldestOpen(Overlap overlap)
    {
        overlap.Owner = overlap.Open.Count > 0 ? overlap.Open[0] : null;
        overlap.OwnerShown = null;
        overlap.HasDecisionFailed = false;
    }

    /// <summary>
    /// Queues the page that a navigation has shown while another one of those that it overlaps is still under way, or was
    /// abandoned, so that the page is recorded without waiting for that one. Called with the lock of the state held.
    /// </summary>
    /// <param name="state">The navigations of the window.</param>
    /// <returns><see langword="true"/> if there was such a page.</returns>
    private static bool QueueShown(RootState state)
    {
        var overlap = state.Current;
        if (overlap.LastShown is not { } last) return false;
        // A page inside the page that a move is about to show has the entry of the move
        if (overlap.Destination is { } entry && (entry.Route.IsPrefixOf(last.Shown.Route) || last.Shown.Route.IsPrefixOf(entry.Route))) return false;
        if (last.Shown.AfterFailure() is not { } left) return false;

        Queue(state, overlap, WithRoute(last.Response, last.Shown, left), last.HistoryMode, left);
        return true;
    }

    private static NavigationResponse WithRoute(NavigationResponse response, ShownRoute shown, ShownRoute left)
     => ReferenceEquals(left.Route, shown.Route) ? response : response with { Route = left.Route };

    /// <summary>
    /// Queues what the navigations did, which is not recorded again by one that ends later and decides nothing for the
    /// ones that start later. Called with the lock of the state held.
    /// </summary>
    /// <param name="state">The navigations of the window.</param>
    /// <param name="overlap">The navigations that overlap.</param>
    /// <param name="response">The response that is announced.</param>
    /// <param name="own">What the navigation that showed the page does to the history.</param>
    /// <param name="shown">What is shown.</param>
    private static void Queue(RootState state, Overlap overlap, NavigationResponse response, HistoryMode own, ShownRoute shown)
    {
        var historyMode = DecideHistoryMode(overlap, own, shown);
        // The order is for this publication only: a navigation that was left out and ends later must not use it again
        if (historyMode == HistoryMode.Skip && overlap.MustRecordShownRoute) historyMode = HistoryMode.Push;
        state.Pending.Enqueue(new Publication(overlap, response, historyMode, shown));

        overlap.LastShown = null;
        overlap.IsReset = false;
        overlap.MustRecordShownRoute = false;
        overlap.Destination = null;
        // One that is still under way has not decided anything yet
        if (overlap.Owner is not { IsCompleted: false, IsAbandoned: false }) PassDecisionToOldestOpen(overlap);
    }

    /// <summary>
    /// Decides what the navigations that overlap do to the history. Called with the lock of the state held.
    /// </summary>
    private static HistoryMode DecideHistoryMode(Overlap overlap, HistoryMode own, ShownRoute shown)
    {
        if (overlap.IsReset) return HistoryMode.Reset;
        // Nobody waited for an abandoned navigation, so it has the last word for itself. A navigation that is still under
        // way or that failed decides nothing for the others either, such as a reset whose handler of the failure goes
        // elsewhere
        if (overlap.OwnerShown is not { } page || overlap.HasDecisionFailed) return own;
        // The history has the page of a move already, and the pages inside it belong to its entry. Another page that was
        // opened while the move was under way and is shown after it is a page of its own
        if (overlap.Owner!.HistoryMode == HistoryMode.Skip && !page.IsPrefixOf(shown.Route)) return own;
        return overlap.Owner.HistoryMode;
    }

    /// <summary>
    /// Tells whether another navigation is under way beside this one, or has shown a page that waits to be recorded.
    /// </summary>
    /// <param name="navigation">The navigation, which has not ended.</param>
    /// <returns><see langword="true"/> if there is one.</returns>
    internal bool IsFollowed(RouteNavigation navigation)
    {
        lock (navigation.State)
        {
            return navigation.Overlap.LastShown is not null || navigation.Overlap.Open.Any(other => other != navigation);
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
                if (overlap.Owner == navigation)
                {
                    overlap.OwnerShown = shown.Route;
                    overlap.HasDecisionFailed = !response.Success;
                    // The next move is counted from the position of the history again, which this one has moved or left
                    overlap.Destination = null;
                }
            }

            // A reset that failed does not lose the way back, also when it has shown a part of its pages
            var own = !response.Success && navigation.HistoryMode == HistoryMode.Reset ? HistoryMode.Push : navigation.HistoryMode;
            var hasShown = response.Success || navigation.ShownPart is not null;
            // Kept for the case that the one that ends last shows nothing: what is shown then is the page of this one, so
            // its response, route and effect on the history are published instead
            if (hasShown)
            {
                overlap.LastShown = (response, own, shown);
                overlap.IsReset |= own == HistoryMode.Reset;
            }

            // Navigations that were superseded record and announce nothing
            if (overlap.Open.Count > 0 || overlap != state.Current) return false;

            // A page that was shown meanwhile is not lost when the one that ends last failed. That one can have closed the
            // dialog that was opened meanwhile, or the dialog can have lost the page that opened it
            if (!hasShown)
            {
                if (overlap.LastShown is { } last && last.Shown.AfterFailure() is { } left)
                {
                    shown = left;
                    response = WithRoute(last.Response, last.Shown, left);
                    own = last.HistoryMode;
                }
                else
                {
                    // Nothing was shown, so nothing is recorded, whichever of them decides
                    overlap.IsReset = false;
                    overlap.HasDecisionFailed = true;
                    overlap.MustRecordShownRoute = false;
                    own = HistoryMode.Skip;
                }
            }

            Queue(state, overlap, response, own, shown);
            return true;
        }
    }

    /// <inheritdoc />
    public ValueTask PublishPendingAsync(Navigator navigator, bool isOpenIncluded = false)
    {
        var root = navigator.RootNavigator;
        if (!states.TryGetValue(root, out var state)) return default;
        lock (state)
        {
            if (isOpenIncluded) QueueShown(state);
            if (state.Pending.Count == 0) return default;
        }

        return root.Dispatcher.EnqueueAsync(() => PublishPending(root, state));
    }

    /// <inheritdoc />
    public JournalEntry? DestinationOf(Navigator navigator)
    {
        if (!states.TryGetValue(navigator.RootNavigator, out var state)) return null;
        lock (state)
        {
            return state.Current.Destination;
        }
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
                // Recorded in the same step, so that no move can start between the question and the record. The listeners
                // are told outside of the lock
                publication = publication with { Changes = Record(root, publication) };
            }

            Announce(root, publication);
        }
    }

    private IReadOnlyCollection<JournalChangedEventArgs> Record(Navigator root, Publication publication)
    {
        if (publication.HistoryMode == HistoryMode.Skip) return [];

        var shown = publication.Shown;
        var route = options.Value.DialogsInHistory ? shown.Route : shown.Page;
        if (!route.Segments.IsEmpty)
        {
            // The first pages of a route that failed are shown, and the address bar keeps the whole route: a reload asks for
            // it again, as a browser asks again for the address of a page that it could not load
            var requested = (publication.Response as NavigationFailedResponse)?.RequestedRoute;
            if (!options.Value.DialogsInHistory) requested = requested?.WithoutDialog();
            var isPart = requested is not null && route.IsPrefixOf(requested) && !route.IsSameLocationAs(requested);
            return root.Journal.RecordShownQuietly(route, publication.HistoryMode, shown.Page, isPart ? requested!.ToPath() : null);
        }

        // No page is left to be the only entry, as after a dialog that was shown over no page
        return publication.HistoryMode == HistoryMode.Reset ? root.Journal.ClearQuietly() : [];
    }

    /// <summary>
    /// Tells the listeners of the history what a navigation changed in it. One that throws is logged: the page is shown and
    /// recorded, and the change of the route is announced all the same.
    /// </summary>
    /// <param name="root">The root navigator of the window.</param>
    /// <param name="changes">The changes, in the order in which they were made.</param>
    internal void AnnounceHistory(Navigator root, IReadOnlyCollection<JournalChangedEventArgs> changes)
    {
        try
        {
            root.Journal.Announce(changes);
        }
#pragma warning disable CA1031 // Do not catch general exception types
        catch (Exception ex)
#pragma warning restore CA1031 // Do not catch general exception types
        {
            logger.LogError(ex, "A listener of the history failed");
        }
    }

    private void Announce(Navigator root, Publication publication)
    {
        var response = publication.Response;
        var shown = publication.Shown;
        AnnounceHistory(root, publication.Changes);
        if (logger.IsEnabled(LogLevel.Trace))
        {
            logger.LogTrace("Route changed to {Route}, navigation {Success}", shown.Route.ToPath(), response.Success ? "succeeded" : "failed");
        }

        var args = new RouteChangedEventArgs(root.Region, shown.Leaf) { Response = response };
        foreach (var listener in Delegate.EnumerateInvocationList(RouteChanged))
        {
            try
            {
                listener(this, args);
            }
#pragma warning disable CA1031 // Do not catch general exception types
            catch (Exception ex)
#pragma warning restore CA1031 // Do not catch general exception types
            {
                // Whoever listens to the change must not break the navigation that has already happened, and does not
                // keep it from the others
                logger.LogError(ex, "Failed to announce the change of the route");
            }
        }
    }
}
