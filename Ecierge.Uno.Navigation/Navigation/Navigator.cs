namespace Ecierge.Uno.Navigation;

using System;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Navigators;
using Ecierge.Uno.Navigation.Routing;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.UI.Dispatching;

/// <summary>
/// Implementation of navigation for a specific region type
/// </summary>
public abstract class Navigator
{
    private readonly Lazy<ILogger> logger;
    private readonly WeakReference<Navigator?> child = new(null);
    // The region that the page attached under a dialog, which is the child until it is closed
    private readonly WeakReference<Navigator?> covered = new(null);
    private readonly NavigationAttempts attempts = new();
    // Cancelled when the page that the region is inside of is taken out; never for the root region
    private CancellationToken pageAroundRemoved;

    /// <summary>
    /// Creates a navigator. A navigator is created by the <see cref="NavigationScope"/> of its region, which provides
    /// everything that the navigator needs.
    /// </summary>
    /// <param name="serviceProvider">The services of the scope of the region.</param>
    /// <exception cref="InvalidOperationException">The services have no region, so the navigator was not created by a scope.</exception>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="serviceProvider"/> is <see langword="null"/>.
    /// </exception>
    protected Navigator(IServiceProvider serviceProvider)
    {
        ServiceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
        Region = serviceProvider.GetService<Regions.NavigationRegion>()
            ?? throw new InvalidOperationException($"{GetType().Name} must be created by a navigation scope, which provides the region of the navigator.");
        Dispatcher = serviceProvider.GetRequiredInstance<INavigationDispatcher>();
        NavigationStatus = serviceProvider.GetRequiredService<INavigationStatus>();
        logger = new(() => serviceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(this.GetType()));
    }

    /// <summary>
    /// Gets the region that the navigator navigates in.
    /// </summary>
    protected internal Regions.NavigationRegion Region { get; }

    /// <summary>
    /// Gets the services of the scope of the region.
    /// </summary>
    public IServiceProvider ServiceProvider { get; }

    /// <summary>
    /// Gets the dispatcher that the navigation work is run on.
    /// </summary>
    public INavigationDispatcher Dispatcher { get; }

    /// <summary>
    /// Gets the status that announces the start and the end of the navigation of a route.
    /// </summary>
    public INavigationStatus NavigationStatus { get; }

    /// <summary>
    /// Gets the control that the navigator shows the content of its region in, or <see langword="null"/> if the
    /// region has no control, as the region of a dialog that is not shown yet.
    /// </summary>
    public FrameworkElement? Target => Region.Target;

    /// <summary>
    /// Gets the navigator of the region that contains this one, or <see langword="null"/> for the root navigator.
    /// </summary>
    public Navigator? Parent => Region.Parent?.Navigator;

    /// <summary>
    /// Gets the navigator of the root region of the window.
    /// </summary>
    public Navigator RootNavigator => Region.RootRegion.Navigator;

    /// <summary>
    /// Gets a value that tells whether this is the root navigator of a window.
    /// </summary>
    public bool IsRoot => Region.IsRoot;

    /// <summary>
    /// Gets the scope of the services of the region.
    /// </summary>
    protected NavigationScope Scope => Region.Scope;

    /// <summary>
    /// Gets the history of the window: the routes that the user visited. It is the same for all the navigators of
    /// the window.
    /// </summary>
    // Read from the scope of the root region, which has it before the root navigator exists: a constructor can use it
    public NavigationJournal Journal => Region.RootRegion.Scope.ServiceProvider.GetRequiredInstance<NavigationJournal>();

    /// <summary>
    /// Gets the logger of the navigator.
    /// </summary>
    protected ILogger Logger => logger.Value;

    /// <summary>
    /// Gets the navigator of the region inside the content of this region, or <see langword="null"/> if the content
    /// has no region or it is not attached yet.
    /// </summary>
    public Navigator? ChildNavigator
    {
        get { child.TryGetTarget(out var value); return value; }
        internal set
        {
            child.TryGetTarget(out var oldNavigator);
            // A region is attached by the page that is shown, also while a newer page is created; a dialog can be opened by
            // the newer one
            if (value is not null)
            {
                value.Route = value is IDialogNavigator ? NewestRoute : Route;
                value.pageAroundRemoved = attempts.PageAround.Removed.Token;
                value.RestoreLate();
            }

            child.SetTarget(value);

            ChildNavigatorChanged?.Invoke(this, new NavigatorChangedEventArgs(oldNavigator, value));
        }
    }

    /// <summary>
    /// Raised when the navigator of the region inside the content of this region changes.
    /// </summary>
    public event EventHandler<NavigatorChangedEventArgs>? ChildNavigatorChanged;

    /// <summary>
    /// Raised when the navigator has shown a page, has put back what it showed before a page that was not created, or has
    /// been emptied, after its <see cref="Route"/> was set. The navigator of a dialog raises it also when the dialog was
    /// closed, after the region under it let go of it.
    /// </summary>
    internal event EventHandler? ShownPageChanged;

    /// <summary>
    /// Gets a value that tells whether the region shows what it showed when its page was hidden or under a dialog, or what
    /// its control had selected already when the region was attached, and no navigation has shown a page in it since. A
    /// move to a whole route empties what such a region shows below the route.
    /// </summary>
    internal bool IsRestored { get; private set; }

    /// <summary>
    /// The number of the page that a whole route ended at, before the page had attached a region.
    /// </summary>
    private long? endOfRoute;

    /// <summary>
    /// Marks that a whole route ends at the page that the region shows, which has attached no region yet. What the control
    /// of a region that the page attaches later still shows is not a part of the route, so it is taken out (see
    /// <see cref="TryRestoreShown"/>), until the region shows another page.
    /// </summary>
    internal void EndRouteHere() => endOfRoute = ShownPage;

    /// <summary>
    /// What the control of the region showed when the region was attached, while the page around it had no value yet that the
    /// segment needs, or <see langword="null"/>.
    /// </summary>
    private (NameSegment Segment, Routing.Route? ShownBefore)? unrestored;

    /// <summary>
    /// Takes the navigator of a region that was just attached inside the content of this region, or that of a dialog
    /// over it. A page can attach its region while a dialog is open over the page: the dialog stays the last step of the
    /// route until it is closed, and the region follows the page then.
    /// </summary>
    /// <param name="navigator">The navigator of the new region.</param>
    internal virtual void AttachChildNavigator(Navigator navigator)
    {
        if (navigator is IDialogNavigator || ChildNavigator is not IDialogNavigator)
        {
            ChildNavigator = navigator;
            return;
        }

        // The region gets the route of its page now, so that what its control shows already follows that route
        covered.SetTarget(navigator);
        navigator.StartAt(Route);
        navigator.pageAroundRemoved = attempts.PageAround.Removed.Token;
    }

    /// <summary>
    /// Gives the navigator of a region that does not become a <see cref="ChildNavigator"/> yet the route of its page,
    /// as becoming one does.
    /// </summary>
    /// <param name="page">The route from the root to the page that the region is in.</param>
    internal void StartAt(Routing.Route page)
    {
        Route = page;
        RestoreLate();
    }

    /// <summary>
    /// Takes what the control showed when the region was attached as shown, once the page around the region has the value
    /// that it could not be shown without.
    /// </summary>
    private void RestoreLate()
    {
        if (unrestored is { } shown && !ShowsPage && Route.CanAdd(shown.Segment)) TryRestoreShown(shown.Segment, shown.ShownBefore);
    }

    /// <summary>
    /// Lets go of the navigator of a dialog that was shown over the content of this region, so that the content, with the
    /// region that it attached under the dialog, is the last thing that the region shows again.
    /// </summary>
    /// <param name="dialog">The navigator of the dialog.</param>
    internal void DetachDialog(Navigator dialog)
    {
        if (!ReferenceEquals(ChildNavigator, dialog)) return;

        ChildNavigator = null;
        FindChildNavigator();
        // Whoever waits for a region inside the dialog stops waiting
        dialog.ShownPageChanged?.Invoke(dialog, EventArgs.Empty);
    }

    /// <summary>
    /// Finds the region of the page of <see cref="Route"/>, which was just shown or is not under a dialog any more. The
    /// default takes the region that the page attached under the dialog: a page that is created for a navigation
    /// attaches its region only when it is loaded. Nothing is found while a dialog is open over the page, as whoever hears
    /// of the closing of a dialog can have opened the next one: the region stays under that one.
    /// </summary>
    private protected virtual void FindChildNavigator()
    {
        if (ChildNavigator is IDialogNavigator || !covered.TryGetTarget(out var navigator)) return;

        covered.SetTarget(null);
        if (!navigator.Region.IsDetached) TakeBackChildNavigator(navigator);
    }

    /// <summary>
    /// Makes a region of the page that is shown the child again. It still shows what it showed when the page was hidden or
    /// under a dialog, with the regions inside it, so that stays in the route. A region that shows no page gets the route of
    /// the page, whose value can have changed; pages of another value were removed from the region before.
    /// </summary>
    /// <param name="navigator">The navigator of the region.</param>
    private protected void TakeBackChildNavigator(Navigator navigator)
    {
        navigator.IsRestored = Route.IsPrefixOf(navigator.Route);
        for (var region = navigator.IsRestored ? navigator.ChildNavigator : null; region is not null; region = region.ChildNavigator)
        {
            region.IsRestored = true;
        }

        if (navigator is { IsRestored: true, ShowsPage: true }) RestoreChildNavigator(navigator);
        else ChildNavigator = navigator;
    }

    /// <summary>
    /// Gets the navigator of the region inside the content of this region.
    /// </summary>
    /// <returns>The child navigator.</returns>
    /// <exception cref="InvalidOperationException">The content has no region.</exception>
    public Navigator RequireChildNavigator()
     => ChildNavigator
        ?? throw new InvalidOperationException($"The region '{Region.Segment.Name}' has no child region attached.");

    /// <summary>
    /// Gets the navigator of the region inside the content of this region, if there is one.
    /// </summary>
    /// <param name="childNavigator">The child navigator.</param>
    /// <returns><see langword="true"/> if the region has a child region.</returns>
    public bool TryGetChildNavigator([NotNullWhen(true)] out Navigator? childNavigator)
    {
        childNavigator = ChildNavigator;
        return childNavigator is not null;
    }

    /// <summary>
    /// Gets the navigator of the innermost region, following the child navigators down from this one.
    /// </summary>
    public Navigator LeafNavigator
    {
        get
        {
            Navigator leafNavigator = this;
            while (leafNavigator.ChildNavigator is not null)
            {
                leafNavigator = leafNavigator.ChildNavigator;
            }
            return leafNavigator;
        }
    }

    /// <summary>
    /// Gets the current route of the navigator: the route from the root to the segment that the navigator shows.
    /// </summary>
    public Routing.Route Route { get; private set; } = Routing.Route.Empty;

    /// <summary>
    /// Gets the route from the root to the newest page of the region: the one that the navigator is creating or selecting,
    /// or else the one that it shows. A page can open a dialog while it is created, which is over that page although the
    /// region does not record it yet.
    /// </summary>
    internal Routing.Route NewestRoute => attempts.Pending?.Route ?? Route;

    /// <summary>
    /// Gets the route from the root to the page that the region is in, or <see langword="null"/> for the root region. The
    /// page can be hidden, and then it is not the one that the region around it shows.
    /// </summary>
    internal Routing.Route? RouteAround => Parent?.RouteOfPage(Region.Segment);

    /// <summary>
    /// Gets the route of a page that the region keeps with the mandatory value that it was shown for, or
    /// <see langword="null"/> if the region keeps no such page. A request that names the page without a value is for that
    /// value: the page stays as it is, and the region inside it, which shows what it showed for the value, goes on with it.
    /// The default is the page that is shown, when a navigation to it leaves it as it is.
    /// </summary>
    /// <param name="request">The request that names the page.</param>
    /// <returns>The route from the root to the page, which ends with its value.</returns>
    private protected virtual Routing.Route? RouteOfKeptValue(NameSegmentNavigationRequest request)
     => Route.LastNamedSegment?.NameSegment == request.Segment && KeepsContent(request) ? WithMandatoryValue(Route) : null;

    /// <summary>
    /// Gets the route if it ends with a mandatory value.
    /// </summary>
    /// <param name="route">The route.</param>
    /// <returns>The route, or <see langword="null"/>.</returns>
    private protected static Routing.Route? WithMandatoryValue(Routing.Route? route)
     => route is { Segments: [.., DataSegmentInstance { DataSegment.IsMandatory: true }] } ? route : null;

    /// <summary>
    /// Gets the route from the root to a page of the region, for the region inside that page. The default is the route of
    /// the page that is shown, because a page replaces the one before it; a selector keeps the pages that it hides. A
    /// dialog is no page of the region: it is over the newest one (see <see cref="NewestRoute"/>).
    /// </summary>
    /// <param name="page">The segment of the page, or of a dialog over the region.</param>
    /// <returns>The route.</returns>
    internal virtual Routing.Route RouteOfPage(NameSegment page) => page is DialogSegment ? NewestRoute : Route;

    /// <summary>
    /// Gets the number of a page of the region, for the region inside that page. A page that takes its place has another
    /// number, and so has the page itself when it gets another value, also one that it had before. The default is the
    /// number of the page that is shown (see <see cref="ShownPage"/>); a selector numbers the page of every item on its
    /// own, as it keeps the pages that it hides.
    /// </summary>
    /// <param name="page">The segment of the page.</param>
    /// <returns>The number.</returns>
    internal virtual long NumberOfPage(NameSegment page) => ShownPage;

    /// <summary>
    /// Gets the route to the page of an item that the user selects in the control of the region, which starts in the
    /// region. The default has only the item; a selector shows the page again as it was shown last.
    /// </summary>
    /// <param name="item">The segment of the item.</param>
    /// <returns>The route.</returns>
    internal virtual Routing.Route RouteOfItem(NameSegment item) => Routing.Route.Empty.Add(item);

    /// <summary>
    /// Gets the route that the navigator was asked to navigate to last.
    /// </summary>
    public Routing.Route RequestedRoute { get; private set; } = Routing.Route.Empty;

    /// <summary>
    /// Gets what the navigator shows in its region since its last navigation: the view of a page, or what a selector
    /// selected. A navigation that was skipped keeps what was shown.
    /// </summary>
    internal object? Content { get; private set; }

    /// <summary>
    /// Gets a value that tells whether the navigator is creating or selecting a page that the region does not record
    /// yet, so that its <see cref="Route"/> is still that of the page before.
    /// </summary>
    internal bool IsNavigating => CreatingAttempt is not null;

    /// <summary>
    /// Gets the newest navigation of the region whose page is being created or selected, or <see langword="null"/> if none
    /// is.
    /// </summary>
    internal NavigationAttempts.Attempt? CreatingAttempt => attempts.Pending;

    /// <summary>
    /// Gets the number of the page that the region records as shown. A navigation that shows a page gives the region
    /// the next number, also when the page has the route of the one before, as a view that a navigator creates for every
    /// navigation does; a navigation that finds its page shown already leaves it as it is, unless the page gets another
    /// value.
    /// </summary>
    internal long ShownPage => attempts.Shown;

    /// <summary>
    /// Gets the order in which the navigation that has shown the page of the region was started in the window, or 0 if the
    /// region shows none that a navigation of a route has shown.
    /// </summary>
    internal long OrderOfShownPage => attempts.Page.Order;

    /// <summary>
    /// Gets the newest navigation of the region that has started, or <see langword="null"/> if none has. While a page is
    /// created it is the navigation that creates it, unless a newer one has started meanwhile.
    /// </summary>
    internal NavigationAttempts.Attempt? LatestAttempt => attempts.Latest;

    /// <summary>
    /// Tells whether the region does not show the page of a navigation any more, or will not show it.
    /// </summary>
    /// <param name="attempt">The navigation, as <see cref="LatestAttempt"/> gave it.</param>
    /// <returns><see langword="true"/> if the region has something else instead of the page of the navigation.</returns>
    internal bool IsPageLost(NavigationAttempts.Attempt attempt) => attempts.IsPageLost(attempt);

    /// <summary>
    /// Tells whether the region has taken a page back because its view was not loaded.
    /// </summary>
    /// <param name="shownPage">The number that the region gave the page (see <see cref="ShownPage"/>).</param>
    /// <returns><see langword="true"/> if the page was taken back.</returns>
    internal bool IsTakenBack(long shownPage) => attempts.IsTakenBack(shownPage);

    /// <summary>
    /// Gets the route of the innermost navigator, which is the route that is shown.
    /// </summary>
    public Routing.Route ActualRoute => LeafNavigator.Route;

    /// <summary>
    /// Gets the part of the shown route that starts with the segment of this navigator.
    /// </summary>
    public Routing.Route TailRoute => LeafNavigator.Route.TrimHead(Route);

    /// <summary>
    /// Asks the registered authorization services whether the route may be navigated.
    /// </summary>
    /// <param name="route">The route to check.</param>
    /// <returns>
    /// Allowed if at least one service allows the route and none that denies it is alone; denied otherwise.
    /// </returns>
    public async Task<NavigationRuleResult> IsAllowedToNavigateAsync(Routing.Route route)
    {
        var checkers = ServiceProvider.GetServices<IAuthorizationService>().ToList();
        bool isProhibited = false;
        bool isAllowed = false;
        var errors = new List<string>();
        var exceptions = new List<Exception>();
        foreach (var checker in checkers)
        {
            try
            {
                var ruleResult = await checker.CanNavigateAsync(route);
                if (!ruleResult.IsAllowed)
                {
                    isProhibited = true;
                    errors.AddRange(ruleResult.Reasons);
                }
                else
                {
                    isAllowed = true;
                }
            }
            catch (Exception ex)
            {
                exceptions.Add(ex);
                if (Debugger.IsAttached) Debugger.Break();
                Logger.LogError(ex, "Navigation rule checker of type {type} crashed", checker.GetType());
            }
        }

        if (isProhibited && !isAllowed)
        {
            return NavigationRuleResult.Deny(errors);
        }
        if (!isAllowed && exceptions.Any())
        {
            return NavigationRuleResult.Deny("All rule checkers crashed");
        }
        if (isAllowed)
        {
            return NavigationRuleResult.Allow();
        }

        return NavigationRuleResult.Deny(errors);
    }

    /// <summary>
    /// Gets the route that the navigator has once it has shown the page of the request, from the route of the region
    /// around it as it is now.
    /// </summary>
    /// <param name="request">The request to navigate.</param>
    /// <returns>The route from the root to the page.</returns>
    /// <exception cref="InvalidOperationException">The segment of the request is not nested in the segment of the region around.</exception>
    /// <exception cref="NotSupportedException">The request is of a kind that the navigator does not know.</exception>
    internal Routing.Route RouteOf(NavigationRequest request) => RouteOf(request, RouteAround);

    private Routing.Route RouteOf(NavigationRequest request, Routing.Route? around)
    {
        var requestData = request.WithoutDataBelow(around);
        var parentRoute = around ?? new Routing.Route(requestData);

        Routing.Route route;
        switch (request)
        {
            case NameSegmentNavigationRequest nameRequest:
                route = parentRoute.Add(nameRequest.Segment, requestData);
                // The page keeps the mandatory value that it has, which a request that only names the page leaves out
                if (RouteOfKeptValue(nameRequest) is { } kept) route = route.WithValueOf(kept);
                break;
            case PrimitiveDataSegmentNavigationRequest dataRequest:
                DataSegment segment = dataRequest.Segment;
                var primitive = dataRequest.RouteDataPrimitive;
                route = parentRoute.Add(segment, primitive, null, requestData);
                break;
            case TaskDataSegmentNavigationRequest dataRequest:
                segment = dataRequest.Segment;
                primitive = dataRequest.RouteDataPrimitive;
                var data = dataRequest.RouteDataTask;
                route = parentRoute.Add(segment, primitive, data, requestData);
                break;
            case DialogSegmentNavigationRequest dialogRequest:
                route = dialogRequest.DataStep is { } value
                    ? parentRoute.Add(value.DataSegment, value.Primitive, value.Data, requestData)
                    : parentRoute.Add(dialogRequest.Segment, requestData);
                break;
            default:
                throw new NotSupportedException("Unsupported request type");
        }

        // The history records this route, and opens a dialog of it again with what the caller gave for it
        return route.WithGivenBelow(parentRoute, request.Route.Given);
    }


    /// <summary>
    /// Navigates to a specific request
    /// </summary>
    /// <param name="request">The request to navigate to</param>
    /// <returns>The navigation response (awaitable)</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// The request is for a dialog that has no view, or for whose view no navigator is registered. It is thrown, not
    /// returned as a failed result.
    /// </exception>
    public async ValueTask<NavigationResult> NavigateAsync(NavigationRequest request)
    {
        request = request ?? throw new ArgumentNullException(nameof(request));

        // Merge navigation data first, so rules see non-null Data
        var mergedRoute = request.Route with
        {
            Data = (RouteAround?.Data ?? NavigationData.Empty).Union(request.Route.Data)
        };
        request = request with { Route = mergedRoute };

        var navigationRuleResult = await IsAllowedToNavigateAsync(mergedRoute);
        if (!navigationRuleResult.IsAllowed)
        {
            return NavigationResult.Denied(navigationRuleResult.Reasons);
        }

        // The user can go back or forward, or on to another page, while the rules are asked; no page of the navigation
        // that was left is created
        if (request.IsGivenUp) return SupersededResult();

        if (request is DialogSegmentNavigationRequest dialogRequest && !dialogRequest.Handle)
            return await NavigateDialogAsync(dialogRequest);

        // A navigation can be started on another thread, and then it waits for the thread of the user interface here
        var startedBefore = attempts.Started;
        var result = await Dispatcher.EnqueueAsync(() => ShowPageAsync(request, startedBefore));
        if (result.ShownPage is not { } shown) return result;

        // A move, or another navigation that replaced the view before it was loaded, leaves nothing to wait for: a view
        // that was taken out never loads, with the page around its region or alone
        var reasonsToLeave = new List<CancellationToken> { request.Superseded, result.PageRemoved };
        for (var region = this; region is not null; region = region.Parent) reasonsToLeave.Add(region.pageAroundRemoved);
        using var left = CancellationTokenSource.CreateLinkedTokenSource([.. reasonsToLeave]);
        // A selector can hide a page around the region too, which stays then, and its view does not load while it is
        // hidden. The user can close the dialog that the page is in as well
        void LeaveIfGivenUp()
        {
            if (!request.IsGivenUp) return;

            try
            {
                left.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The wait has ended meanwhile, when the navigation goes on in another thread than that of the change
            }
        }

        using var changes = new RegionChanges(this, LeaveIfGivenUp);
        LeaveIfGivenUp();
        try
        {
            // The view is a control, which is read on the thread of the user interface only
            await Dispatcher.EnqueueAsync(() => WaitForVisualTree(left.Token));
        }
        catch (OperationCanceledException) when (left.IsCancellationRequested)
        {
            return SupersededResult();
        }
        catch (TimeoutException ex)
        {
            // The view was not loaded, so the regions inside it do not exist and this region would show the rest of
            // the route in its place. The step is forgotten, so that the next navigation shows it again, also a
            // repeat of this one; a newer navigation that has taken the region over keeps what it shows. A region
            // that cannot take the view out shows it still, so it keeps the step
            attempts.Withdraw(
                shown,
                () =>
                {
                    if (!TryClearContent()) return false;

                    ForgetShownStep();
                    return true;
                }
            );
            await TakeBackUnloadedPageAsync();
            // Asked after the wait for the thread, during which a newer navigation can show its page
            return new NavigationResult(ex.Message) { IsReplaced = attempts.IsReplaced(shown) };
        }

        attempts.Loaded(shown);
        return result;
    }

    private protected static NavigationResult SupersededResult() => new("The navigation was superseded") { IsReplaced = true };

    /// <summary>
    /// Shows the page of the request and records it. This is one work of the thread of the user interface: the route of
    /// the region, the name of the segment on the control and the region inside the page change with what is on the
    /// screen, and another navigation or the user comes before all of it or after it.
    /// </summary>
    /// <param name="request">The request to navigate.</param>
    /// <param name="startedBefore">
    /// The value of <see cref="NavigationAttempts.Started"/> before the navigation waited for the thread.
    /// </param>
    /// <returns>
    /// The result of the navigation. It has no <see cref="NavigationResult.ShownPage"/> if the region has recorded
    /// nothing.
    /// </returns>
    private async ValueTask<NavigationResult> ShowPageAsync(NavigationRequest request, long startedBefore)
    {
        // Asked again on the thread of the user interface, which the navigation may have waited for. A newer navigation can
        // have taken the region over meanwhile
        bool IsLeft() => request.IsGivenUp || attempts.IsOvertakenSince(startedBefore);
        if (IsLeft()) return SupersededResult();

        // A dialog that is open must not stay over a page that is replaced, nor over the pages that a selector inside it hides
        if (await CloseDialogsBelowAsync(dialogs => IsLeft() || KeepsDialogs(request, dialogs), RemovesPage && !KeepsContent(request)) is { } reason)
            return new NavigationResult(reason);
        // A dialog can take a while to close, and the user can go on meanwhile
        if (IsLeft()) return SupersededResult();

        // Before anything changes: a page whose region cannot be emptied keeps the value that the region has
        if (await PrepareKeptPageAsync(request) is { } failure) return failure;

        // The page is created for the pages that are around it now, which can change until it is shown
        var around = RouteAround;
        var page = RouteOf(request, around);
        var oldChildNavigator = ChildNavigator;
        var oldRequestedRoute = RequestedRoute;
        // When the same level navigation happened, the child navigator should be null
        // if no nested navigation happened
        ChildNavigator = null;
        RequestedRoute = request.Route;
        var restoreScopedInstances = request.Route.ApplyScopedInstanceServices(ServiceProvider);
        var shownBefore = attempts.Shown;
        var attempt = attempts.Begin(
            page,
            () =>
            {
                // An older navigation can show its page while this one is under way, and then the region inside that
                // page is the child, not the one from before both. The page that is shown can also attach its region only
                // after this one has started, and then that region stays
                if (attempts.Shown == shownBefore && oldChildNavigator is not null) PutBackChildNavigator(oldChildNavigator);
                RequestedRoute = oldRequestedRoute;
                restoreScopedInstances();
            },
            restoreScopedInstances,
            request.Order
        );

        NavigationResult result;
        attempts.Open(attempt);
        try
        {
            result = await NavigateCoreAsync(request with { IsOvertaken = () => attempts.IsOvertaken(attempt) });
        }
        catch
        {
            await PutBackAsync(attempt);
            throw;
        }
        finally
        {
            attempts.Close(attempt);
        }

        if (!result.Success)
        {
            await PutBackAsync(attempt);
            return result;
        }

        NavigationAttempts.Attempt? replaced = null;
        if (result.IsSkipped)
        {
            // A page that is shown already changes nothing, so what was prepared for it is put back
            if (attempts.Abandon(attempt) is { } undo)
            {
                undo();
                oldChildNavigator?.Route.ApplyScopedInstanceServices(ServiceProvider);
            }

            // The page does not get the value of a navigation that nobody waits for any more
            if (request.IsGivenUp) return result;
        }
        else
        {
            if (!attempts.Succeed(attempt, isLeft: request.IsGivenUp, out replaced)) return result;

            Content = result.Result;
            IsRestored = false;
            unrestored = null;
        }

        Target?.SetNestedSegmentName(result.Request.NameSegment.Name);
        // The request of the result has the task that loads the data of the page
        var route = RouteOf(result.Request, around);
        if (result.IsSkipped && !route.IsSameLocationAs(Route)) attempts.Renew();
        Route = route;
        OnPageRecorded();
        if (!result.IsSkipped) FindChildNavigator();
        // The page that stays can have got another value, which its region follows when it shows no page of its own
        else if (ChildNavigator is { ShowsPage: false } region and not IDialogNavigator) region.StartAt(Route);
        result = result with { ShownPage = attempts.Record(attempt), PageRemoved = attempts.Page.Removed.Token };
        ShownPageChanged?.Invoke(this, EventArgs.Empty);
        // Nobody waits any more for the view of the page that was taken out. Whoever did goes on now, and can navigate the
        // region again before this returns, so the region is done with the new page
        if (RemovesPage) replaced?.Removed.Cancel();
        return result;
    }

    /// <summary>
    /// Gets a value that tells whether the page that the region shows is taken out when another one is shown, so that its
    /// view never loads after that. The pages of a selector stay in their items.
    /// </summary>
    private protected virtual bool RemovesPage => true;

    /// <summary>
    /// Gives the region back the state that it had before a navigation whose page was not created, so that the next one
    /// does not start from a half done one, and closes the dialogs that the page opened meanwhile. They are closed first,
    /// while they are a part of what is shown: a dialog that refuses to close stays over the page that the region keeps. A
    /// newer navigation that is under way, or that starts while a dialog closes, keeps the region, and its page the dialogs.
    /// </summary>
    /// <param name="attempt">The navigation.</param>
    private async ValueTask PutBackAsync(NavigationAttempts.Attempt attempt)
    {
        // Those that were open before were closed before the page was created
        await CloseDialogsBelowAsync(_ => !ReferenceEquals(attempts.Pending, attempt));
        var undo = attempts.Abandon(attempt);
        undo?.Invoke();
        if (undo is not null && ChildNavigator is IDialogNavigator)
        {
            // The page that is under the dialog now stays there, also when its view was not loaded
            attempts.KeepUnloaded();
            MoveDialogOverShownPage();
        }
        else
        {
            await TakeBackDuePageAsync();
        }

        ShownPageChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Gives back the region inside the page after a navigation that has not replaced the page. A dialog that is open by
    /// then stays, and the region is under it until it is closed.
    /// </summary>
    /// <param name="navigator">The navigator of the region, if the page has one.</param>
    private void PutBackChildNavigator(Navigator? navigator)
    {
        if (ChildNavigator is IDialogNavigator) covered.SetTarget(navigator);
        else RestoreChildNavigator(navigator);
    }

    /// <summary>
    /// Gives the dialog over the region, and the regions inside the dialog, the route of the page that the region shows:
    /// the page that has opened the dialog was not created, and the dialog has refused to close.
    /// </summary>
    private void MoveDialogOverShownPage()
    {
        for (var region = ChildNavigator; region is not null; region = region.ChildNavigator)
        {
            region.Route = region.Route.MovedOver(Route);
        }
    }

    /// <summary>
    /// Tells whether a navigation to the request leaves what the region shows as it is, as a selector does with the item
    /// that is selected already, so that a dialog over it can stay.
    /// </summary>
    /// <param name="request">The request of the navigation.</param>
    /// <returns><see langword="false"/> by default: the content of the region is replaced.</returns>
    internal virtual bool KeepsContent(NavigationRequest request) => false;

    /// <summary>
    /// Tells whether the dialogs over the region and the regions inside it stay when the region navigates to the request.
    /// They are for the page that the region shows with its value, so they stay only with both, and not when the route
    /// goes on with something in their place: another dialog, or a page in the region that a dialog is open over. A move in
    /// the history keeps the dialog of its entry.
    /// </summary>
    /// <param name="request">The request of the navigation.</param>
    /// <param name="dialogs">The navigators of the dialogs.</param>
    /// <returns><see langword="false"/> if the dialogs are closed first.</returns>
    private bool KeepsDialogs(NavigationRequest request, IReadOnlyList<Navigator> dialogs)
    {
        if (!KeepsContent(request)) return false;

        var page = RouteOf(request);
        if (request.NextStep is { } next && (next.IsDialog || ChildNavigator is IDialogNavigator)) return request.IsDialogOfMove(dialogs[^1], page);

        return !dialogs.Any(dialog => dialog.Route.IsForOtherValueOf(page));
    }

    /// <summary>
    /// Gets the navigator of the region inside the page of the request when a navigation to the request does not create the
    /// page: it keeps the page that the region shows, or shows again one that it has hidden. The region has what it showed
    /// then.
    /// </summary>
    /// <param name="request">The request of the navigation.</param>
    /// <returns>The navigator, or <see langword="null"/> if the page is created or has no region.</returns>
    private protected virtual Navigator? RegionOfKeptPage(NavigationRequest request) => KeepsContent(request) ? ChildNavigator : null;

    /// <summary>
    /// Takes what the route of the request does not have out of the region inside a page that is not created. When the page
    /// is shown for another value than before, for example for the value 2 or without a value after the value 1, the pages
    /// in the region are for the value before: nothing says that they will be replaced, so the region is emptied. A dialog
    /// that the page opened while it was hidden is closed when it is for the value before, or when the route goes on with
    /// another dialog.
    /// </summary>
    /// <param name="request">The request of the navigation that shows the page.</param>
    /// <returns>
    /// The result of the navigation when nobody waits for the page any more, a dialog does not close or the region cannot be
    /// emptied, and then the page must stay as it is; otherwise <see langword="null"/>.
    /// </returns>
    private async ValueTask<NavigationResult?> PrepareKeptPageAsync(NavigationRequest request)
    {
        if (RegionOfKeptPage(request) is not { } region) return null;

        var page = RouteOf(request);
        var isForOtherValue = region.Route.IsForOtherValueOf(page);
        // Emptying the region would drop a dialog from the route while it stays on the screen
        if (isForOtherValue || request.NextStep is { IsDialog: true })
        {
            bool MayStay(IReadOnlyList<Navigator> dialogs) => request.IsGivenUp || (!isForOtherValue && request.IsDialogOfMove(dialogs[^1], page));
            if (await region.CloseDialogsBelowAsync(MayStay, isForOtherValue) is { } reason) return new NavigationResult(reason);
            if (request.IsGivenUp) return SupersededResult();
        }

        return !isForOtherValue || region.TryClear()
            ? null
            : new NavigationResult($"The region that shows '{region.Route.ToPath()}' cannot be emptied to show '{page.ToPath()}'");
    }

    /// <summary>
    /// Gets the navigators of the regions inside the pages of this region that are not a part of what is shown, and are
    /// taken out with their pages. The default is the region that the page attached under a dialog; a selector has those of
    /// the pages that it hides too.
    /// </summary>
    private protected virtual IEnumerable<Navigator> HiddenRegions
     => covered.TryGetTarget(out var navigator) && !navigator.Region.IsDetached ? [navigator] : [];

    /// <summary>
    /// Gets the navigators of the dialogs over the region of the navigator and the regions inside it, the innermost
    /// first.
    /// </summary>
    /// <param name="areHiddenIncluded">
    /// Whether the dialogs that hidden pages opened are among them, after those that are over what is shown. They are on the
    /// screen without their pages, and nothing else closes them when the pages are taken out.
    /// </param>
    /// <returns>The navigators of the dialogs.</returns>
    internal IReadOnlyList<Navigator> DialogsBelow(bool areHiddenIncluded = false)
    {
        var dialogs = new List<Navigator>();
        void AddBelow(Navigator region)
        {
            if (region.ChildNavigator is { } child) Add(child);
            if (!areHiddenIncluded) return;

            foreach (var hidden in region.HiddenRegions) Add(hidden);
        }
        void Add(Navigator region)
        {
            AddBelow(region);
            if (region is IDialogNavigator) dialogs.Add(region);
        }

        AddBelow(this);
        return dialogs;
    }

    /// <summary>
    /// Closes the dialogs over the region and the regions inside it, also the ones that whoever hears of the closing of a
    /// dialog opens. A dialog that was closed and is open again stays, as one that refuses to close does: it would be opened
    /// again every time.
    /// </summary>
    /// <param name="mayStay">Tells whether the dialogs that are open now may stay, which ends the closing.</param>
    /// <param name="areHiddenIncluded">Whether the dialogs that hidden pages opened are closed too.</param>
    /// <returns>Why a dialog stays open, or <see langword="null"/> if all of them are closed or may stay.</returns>
    private async ValueTask<string?> CloseDialogsBelowAsync(Func<IReadOnlyList<Navigator>, bool> mayStay, bool areHiddenIncluded = false)
    {
        HashSet<NameSegment>? closed = null;
        while (DialogsBelow(areHiddenIncluded) is { Count: > 0 } dialogs && !mayStay(dialogs))
        {
            // Compared by reference: a segment refers to the ones around it and inside it, so its hash code never ends
            closed ??= new(ReferenceEqualityComparer.Instance);
            if (dialogs.FirstOrDefault(dialog => closed.Contains(dialog.Region.Segment)) is { } again)
                return $"The dialog '{again.Region.Segment.Name}' was opened again when it closed";

            if (await CloseDialogsAsync(dialogs) is { } reason) return reason;
            closed.UnionWith(dialogs.Select(dialog => dialog.Region.Segment));
        }

        return null;
    }

    /// <summary>
    /// Closes the dialogs in their order, and stops at one that refuses to close.
    /// </summary>
    /// <param name="dialogs">The navigators of the dialogs.</param>
    /// <returns>Why a dialog stays open, or <see langword="null"/> if all of them are closed.</returns>
    internal static async ValueTask<string?> CloseDialogsAsync(IEnumerable<Navigator> dialogs)
    {
        foreach (var dialog in dialogs)
        {
            if (!await ((IDialogNavigator)dialog).CloseNavigator())
                return $"The dialog '{dialog.Region.Segment.Name}' did not close";
        }

        return null;
    }

    /// <summary>
    /// Called once <see cref="Route"/> is that of the page that a navigation has shown or has found shown, or that the
    /// control shows already when the region is attached to it.
    /// </summary>
    private protected virtual void OnPageRecorded() { }

    /// <summary>
    /// Removes a page whose view was not loaded, once no navigation that may replace it is under way.
    /// </summary>
    private async ValueTask TakeBackUnloadedPageAsync()
    {
        // Whether the page is still the one to remove is asked on the thread of the user interface: a newer navigation
        // may show its page while this waits for the thread
        if (attempts.HasWithdrawal) await Dispatcher.EnqueueAsync(TakeBackDuePageAsync);
    }

    /// <summary>
    /// Closes the dialogs over a page whose view was not loaded, and then removes the page. A dialog that refuses to close
    /// stays, and the page stays under it. Nothing is closed or removed while a navigation that may replace the page is
    /// under way, also one that starts while a dialog closes: the page that it shows can have dialogs of its own.
    /// </summary>
    private async ValueTask TakeBackDuePageAsync()
    {
        if (await CloseDialogsBelowAsync(_ => !attempts.IsWithdrawalDue) is null) attempts.TakeWithdrawal()?.Invoke();
        else attempts.KeepUnloaded();
    }

    /// <summary>
    /// Gives the child navigator back with the route that it shows. Setting <see cref="ChildNavigator"/> instead would
    /// give it the route of this navigator, which loses the pages below it from the route and from the history.
    /// </summary>
    /// <param name="navigator">The child navigator, if there was one.</param>
    private protected void RestoreChildNavigator(Navigator? navigator)
    {
        child.TryGetTarget(out var current);
        child.SetTarget(navigator);
        ChildNavigatorChanged?.Invoke(this, new NavigatorChangedEventArgs(current, navigator));
    }

    /// <summary>
    /// Gets the innermost region below this one that is in no dialog, which a dialog is opened over.
    /// </summary>
    internal Navigator LeafUnderDialog
    {
        get
        {
            var region = this;
            while (region.ChildNavigator is { } child and not IDialogNavigator) region = child;
            return region;
        }
    }

    /// <summary>
    /// Gets this region, or the one that the dialog around it is open over when it is inside a dialog.
    /// </summary>
    internal Navigator OutsideDialog
    {
        get
        {
            var outside = this;
            for (var region = this; region is not null; region = region.Parent)
            {
                if (region is IDialogNavigator && region.Parent is { } under) outside = under;
            }

            return outside;
        }
    }

    /// <summary>
    /// The order of the navigation that opens the dialog of this navigator (see <see cref="NavigationRequest.Order"/>).
    /// </summary>
    private long orderOfDialog;

    /// <summary>
    /// Closes the dialog that is open, because only one is open at a time, and moves the history back from it, as when the
    /// user closes it before the next one opens. A dialog that a later navigation has opened stays, and the request is given
    /// up.
    /// </summary>
    /// <param name="request">The request for the next dialog.</param>
    /// <returns>The result when the next dialog cannot be opened, or <see langword="null"/>.</returns>
    private async ValueTask<NavigationResult?> CloseDialogBeforeNextAsync(DialogSegmentNavigationRequest request)
    {
        bool IsLeft() => request.IsGivenUp || (request.Order > 0 && DialogsBelow().Any(dialog => dialog.orderOfDialog > request.Order));

        var open = DialogsBelow();
        if (open.Count == 0) return null;
        if (await CloseDialogsBelowAsync(_ => IsLeft()) is { } reason) return new NavigationResult(reason);

        var closed = open.Where(dialog => !ReferenceEquals(dialog.Parent?.ChildNavigator, dialog)).ToList();
        if (closed.Count > 0)
        {
            // The opening of the dialog may still wait to be recorded, also for the end of this navigation
            await ServiceProvider.GetRequiredService<IRouteUpdater>().PublishPendingAsync(this, isOpenIncluded: true);
            closed.ForEach(DialogHistory.UpdateHistory);
        }

        return IsLeft() ? SupersededResult() : null;
    }

    /// <summary>
    /// Opens a dialog over the innermost region below this one, in place of the dialog that is open. The rules are asked
    /// about the dialog with the data of the page there. When another page takes the place of that page meanwhile, the
    /// dialog, which is not open yet, is for the newer page, and the rules are asked again.
    /// </summary>
    private async ValueTask<NavigationResult> NavigateDialogAsync(DialogSegmentNavigationRequest request)
    {
        while (true)
        {
            if (await Dispatcher.EnqueueAsync(() => CloseDialogBeforeNextAsync(request)) is { } notOpened) return notOpened;

            var dialogScope = Scope.CreateDialogScope(request.Segment, this);
            var navigator = dialogScope.Region.Navigator;
            navigator.orderOfDialog = request.Order;
            var isShown = false;
            try
            {
                var result = await navigator.NavigateAsync(request with
                {
                    Handle = true,
                    Route = request.OpenedOver is { } over && navigator.RouteAround is { } page ? over(page) : request.Route,
                    IsLeft = () => request.IsLeft?.Invoke() == true || !IsAround(navigator)
                });
                isShown = result.Success;
                // A dialog that has been open is not opened again, as the user can have closed it
                if (isShown || result.IsDenied || navigator.ShownPage > 0 || IsAround(navigator) || request.IsGivenUp) return result;
            }
            finally
            {
                // A dialog that is not shown must not stay attached, or it would count as a part of what is shown
                if (!isShown && navigator is IDialogNavigator dialog)
                {
                    var isClosed = await Dispatcher.EnqueueAsync(() => new ValueTask<bool>(dialog.CloseNavigator()));

                    // A view that was never loaded is never unloaded, and nothing else disposes the services of its scope.
                    // A dialog that refuses to close stays, and the unloading of its view disposes them when the user
                    // closes it
                    if (isClosed) dialogScope.Dispose();
                }
            }
        }
    }

    /// <summary>
    /// Tells whether a region is inside what this one shows: every region between them has the next one as its child.
    /// </summary>
    /// <param name="region">The navigator of the region.</param>
    /// <returns><see langword="true"/> if it is, also for this region itself.</returns>
    private bool IsAround(Navigator region)
    {
        for (var current = region; !ReferenceEquals(current, this);)
        {
            if (current.Parent is not { } parent || !ReferenceEquals(parent.ChildNavigator, current)) return false;
            current = parent;
        }

        return true;
    }

    /// <summary>
    /// Removes the content of the region, so that the region is empty as before its first navigation. Going back in
    /// the history to a page that had nothing below it uses it.
    /// </summary>
    /// <returns><see langword="true"/> if the content was removed. The default cannot remove it.</returns>
    protected virtual bool TryClearContent() => false;

    /// <summary>
    /// Empties the region, when its navigator can remove the content, and forgets what the region showed. The region gets
    /// the route of its page, whose value can have changed.
    /// </summary>
    /// <returns><see langword="true"/> if the region is empty.</returns>
    internal bool TryClear()
    {
        // A region that shows no page has nothing to remove, also when its navigator cannot remove the content
        if (ShowsPage && !TryClearContent()) return false;

        // A navigation that is under way has nothing to put back into a region that was emptied, and shows no page there
        var replaced = attempts.Overtake();
        ForgetShownStep();
        replaced.Removed.Cancel();
        return true;
    }

    /// <summary>
    /// Gets a value that tells whether the region shows a page. The route of one that shows none is that of the page that
    /// the region is in.
    /// </summary>
    private bool ShowsPage => Route.LastNamedSegment?.NameSegment != Region.Segment;

    /// <summary>
    /// The region no longer counts as showing anything below the regions that contain it.
    /// </summary>
    private void ForgetShownStep()
    {
        ChildNavigator = null;
        covered.SetTarget(null);
        Route = RouteAround ?? Routing.Route.Empty;
        RequestedRoute = Routing.Route.Empty;
        // What was shown is gone, so nobody asks it to load its data again, and the next page does not get its entities
        Content = null;
        IsRestored = false;
        Route.ApplyScopedInstanceServices(ServiceProvider);
        Target?.ClearNestedSegmentName();
        ShownPageChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Handles an event of the control of the region, such as the selection of an item, which starts a navigation.
    /// Nobody can catch what leaves the handler of an event, and the application would end, so a failure is logged here,
    /// also one of a listener of the navigation.
    /// </summary>
    /// <param name="name">The name of the event.</param>
    /// <param name="handle">Handles the event.</param>
    /// <returns>A task that completes when the event is handled, and does not fail.</returns>
    internal async Task HandleEventAsync(string name, Func<Task> handle)
    {
        ILogger? log = null;
        try
        {
            // Taken first: the navigation can leave the region, whose services are disposed then
            log = Logger;
            await handle();
        }
#pragma warning disable CA1031 // Do not catch general exception types
        catch (Exception ex)
#pragma warning restore CA1031 // Do not catch general exception types
        {
            if (log is null) Trace.TraceError("The region '{0}' failed to handle the event {1} of its control: {2}", Region.Segment.Name, name, ex);
            else log.LogError(ex, "The region '{Segment}' failed to handle the event {Event} of its control", Region.Segment.Name, name);
        }
    }

    /// <summary>
    /// Takes over what the control of the region has already, when the region is attached to the control. A control that
    /// is loaded again keeps its selection and the pages of its items while the region that it had is gone, and the new
    /// region starts at the route of the region around it. A navigator that can tell what its control shows overrides this
    /// and calls <see cref="TryRestoreShown"/>; the default does nothing, so a region shows nothing until it navigates.
    /// </summary>
    /// <param name="pages">
    /// The pages of the last region of the control (see <see cref="ItemPages"/>), which the control still has. There are
    /// none if the control had no region.
    /// </param>
    internal virtual void RestoreShown(ImmutableDictionary<string, ItemPage> pages) { }

    /// <summary>
    /// Gets the pages of the items of the control that were shown, by the names of their segments. The control keeps the
    /// pages that it hides, also when the region is detached from it, and the region that it gets next takes them over (see
    /// <see cref="RestoreShown"/>). The default has none, because only a selector keeps pages that it does not show.
    /// </summary>
    internal virtual ImmutableDictionary<string, ItemPage> ItemPages => ImmutableDictionary<string, ItemPage>.Empty;

    /// <summary>
    /// Takes the page of the segment as the one that the region shows, without navigating to it. The route and the
    /// name of the segment on the control change as a navigation changes them, but nothing is created, selected or
    /// announced, and no entry is recorded: the control shows the page, and the history has it from the navigation that
    /// showed it.
    /// </summary>
    /// <param name="segment">The segment of the page that the control shows.</param>
    /// <param name="shownBefore">
    /// The route to the page as the last region of the control showed it, which <see cref="RestoreShown"/> gets, or
    /// <see langword="null"/> if it did not. The control tells only the segment of the page, and the value that the page is
    /// shown for is taken from this route, with the handle of its entity. A route inside other pages or other values than
    /// those around the region now says nothing about the page.
    /// </param>
    /// <returns>
    /// <see langword="false"/> if the segment cannot follow the route of the region, which then stays as it is. When only the
    /// value of the page around is missing, the page is taken as shown as soon as that page has one. It is also
    /// <see langword="false"/> if a whole route has ended at the page around, and then the page is taken out of the control.
    /// </returns>
    internal bool TryRestoreShown(NameSegment segment, Routing.Route? shownBefore = null)
    {
        RestoreAround(shownBefore);
        if (!Route.CanAdd(segment))
        {
            unrestored = (segment, shownBefore);
            return false;
        }

        unrestored = null;
        if (Parent is { } parent && parent.endOfRoute == parent.ShownPage && TryClearContent()) return false;

        Target?.SetNestedSegmentName(segment.Name);
        var page = Route.Add(segment);
        // Only the page of the segment and its value come from the route: a dialog over the page, or a page inside it,
        // is not what the control shows, and its own navigator shows it
        Route = shownBefore is not null && page.IsPrefixOf(shownBefore)
            ? Route.Join(PageAt(shownBefore, page.Segments.Length)).WithGivenBelow(Route, shownBefore.Given)
            : page;
        OnPageRecorded();
        IsRestored = true;
        OnShownRestored(segment);
        return true;
    }

    /// <summary>
    /// Called when the page that the control shows was taken as the one that the region shows (see
    /// <see cref="TryRestoreShown"/>), also later than the region was attached.
    /// </summary>
    /// <param name="segment">The segment of the page.</param>
    private protected virtual void OnShownRestored(NameSegment segment) { }

    /// <summary>
    /// Takes the page that this region is in as the one that the region around shows, when that region was attached again too
    /// and does not know what its control shows. The page is there, as this region is inside it. A selector knows its item.
    /// </summary>
    /// <param name="shownBefore">The route that the last region of the control showed, or <see langword="null"/>.</param>
    private void RestoreAround(Routing.Route? shownBefore)
    {
        if (shownBefore is null || Parent is not { ShowsPage: false, RemovesPage: true } parent || parent is IDialogNavigator) return;

        parent.RestoreAround(shownBefore);
        var page = Region.Segment;
        if (!parent.Route.CanAdd(page) || !parent.Route.Add(page).IsPrefixOf(shownBefore)) return;

        if (parent.TryRestoreShown(page, shownBefore)) Route = parent.Route;
    }

    /// <summary>
    /// Gets the page that ends at the given depth of a route, with its value and without the steps after it.
    /// </summary>
    /// <param name="route">The route of the pages.</param>
    /// <param name="depth">The number of the steps up to the page, without its value.</param>
    /// <returns>The page as a route of its own, as <see cref="Routing.Route.LastPage"/> gives it.</returns>
    private static Routing.Route PageAt(Routing.Route route, int depth)
    {
        // The value of the page is the step after it
        if (depth < route.Segments.Length && route.Segments[depth] is DataSegmentInstance) depth++;
        return route.Take(depth).LastPage();
    }

    /// <summary>
    /// Shows the content of the request in the region of the navigator.
    /// </summary>
    /// <param name="request">The request to navigate.</param>
    /// <returns>The result of the navigation.</returns>
    protected abstract ValueTask<NavigationResult> NavigateCoreAsync(NavigationRequest request);

    /// <summary>
    /// Waits until the user interface has had the time to create and attach the regions of the content that was
    /// just shown.
    /// </summary>
    /// <returns>A task that completes when the visual tree is ready.</returns>
    public async Task WaitForVisualTreeAsync()
    {
        if (Debugger.IsAttached)
            await Task.Yield();

        if (Target is null)
        {
            // No target, no visual tree
            return;
        }

        var tcs = new TaskCompletionSource();
        if (Dispatcher.TryEnqueue(DispatcherQueuePriority.Low, () => tcs.TrySetResult()))
        {
            await tcs.Task;
        }
    }

    /// <summary>
    /// Gets a value that tells whether the region still shows the page, so that no newer navigation has replaced it. A
    /// page that got a value since, also one that had none before, is another page.
    /// </summary>
    /// <param name="route">The route from the root to the page of this region.</param>
    /// <param name="shownPage">
    /// The number that the region gave the page (see <see cref="ShownPage"/>). A navigator that creates a view for every
    /// navigation can replace the page with a view of its own at the same route, so the route does not tell the page.
    /// </param>
    /// <returns><see langword="true"/> if the page is shown in the region, which can be off the screen.</returns>
    internal bool IsShowing(Routing.Route route, long shownPage) => ShownPage == shownPage && route.IsSameLocationAs(Route);

    /// <summary>
    /// Gets a value that tells whether the region still has the page, also when it does not show it, as a selector that
    /// keeps the pages that it hides.
    /// </summary>
    /// <param name="page">The segment of the page.</param>
    /// <param name="route">The route from the root to the page (see <see cref="RouteOfPage"/>).</param>
    /// <param name="number">The number of the page (see <see cref="NumberOfPage"/>).</param>
    /// <returns><see langword="true"/> if no other page or value has replaced the page.</returns>
    internal bool HasPage(NameSegment page, Routing.Route route, long number)
     => NumberOfPage(page) == number && route.IsSameLocationAs(RouteOfPage(page));

    /// <summary>
    /// Gets a value that tells whether the region is on the screen: every region around it has the next one as its
    /// child. It is not when a newer page has replaced a page around it, when a selector hides such a page or when a
    /// dialog is over one.
    /// </summary>
    internal bool IsOnScreen => RootNavigator.IsAround(this);

    /// <summary>
    /// Waits for the region inside the page that was shown. A page attaches its region when it is laid out, and a page
    /// of a selector is laid out only after its item was selected, so the region can come later than the page.
    /// </summary>
    /// <param name="reached">The pages that the navigation that waits has reached, of which the last one is shown in this region.</param>
    /// <param name="superseded">Ends the wait when the navigation is given up.</param>
    /// <returns>
    /// The navigator of the region, or <see langword="null"/> if the page has attached none in
    /// <see cref="NavigationOptions.RegionTimeout"/>, another page has replaced it or a page around it, also with a view at
    /// the same route, the region was emptied, a dialog was opened over the page or the navigation was given up.
    /// </returns>
    internal async ValueTask<Navigator?> WaitForChildNavigatorAsync(ReachedPages reached, CancellationToken superseded)
    {
        // A dialog that is still created may not be shown at all, and then the page goes on without it
        bool HasChildOrDialog() => ChildNavigator is { } child && !(child is IDialogNavigator && child.ShownPage == 0);

        if (!HasChildOrDialog())
        {
            // Continues later than the events: the region that is announced is not attached to its control yet
            var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnChildNavigatorChanged(object? sender, NavigatorChangedEventArgs e)
            {
                if (HasChildOrDialog()) ended.TrySetResult();
            }
            void OnRegionsChanged()
            {
                if (HasChildOrDialog() || !reached.IsShown) ended.TrySetResult();
            }

            ChildNavigatorChanged += OnChildNavigatorChanged;
            using var changes = new RegionChanges(this, OnRegionsChanged);
            try
            {
                // A page that was replaced already is not waited for: nothing may announce it again
                if (!HasChildOrDialog() && reached.IsShown)
                {
                    var timeout = ServiceProvider.GetRequiredService<IOptions<NavigationOptions>>().Value.RegionTimeout;
                    var timeProvider = ServiceProvider.GetService<TimeProvider>() ?? TimeProvider.System;
                    await ended.Task
                        .WaitAsync(timeout, timeProvider, superseded)
                        .ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
                }
            }
            finally
            {
                ChildNavigatorChanged -= OnChildNavigatorChanged;
            }
        }

        // The page of the caller can have been replaced, also by one at the same route, when the region was attached
        // already, during the wait or while this waits for the thread of the user interface. A dialog over the page,
        // which ends the wait too, is not the region inside it
        Navigator? Read()
         => superseded.IsCancellationRequested || !reached.IsShown || ChildNavigator is IDialogNavigator
            ? null
            : ChildNavigator;
        // The control of a region takes over what it shows right after the region is attached, on the thread of the user
        // interface (see RestoreShown). A caller on another thread reads the region there, which is after that
        return Dispatcher.HasThreadAccess ? Read() : await Dispatcher.EnqueueAsync(Read);
    }

    /// <summary>
    /// Waits until the content that was just shown is loaded. The default does not wait.
    /// </summary>
    /// <param name="cancellationToken">
    /// Tells that nobody waits for the content any more, as when the navigation was superseded: a view that a newer
    /// navigation replaced before it was loaded never loads, so the wait must end and release what it holds.
    /// </param>
    /// <returns>A task that completes when the content is loaded, or is cancelled with the token.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="TimeoutException">
    /// The content is not loaded in time, which fails the navigation before the segments below it.
    /// </exception>
    protected virtual ValueTask WaitForVisualTree(CancellationToken cancellationToken) => ValueTask.CompletedTask;

    /// <summary>
    /// Lets go of the control of the region, which was detached from it. A navigator that handles the events of the
    /// control stops here: the control can get another region, whose navigator handles them from then on.
    /// </summary>
    internal virtual void OnRegionDetached() { }
}
