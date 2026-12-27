namespace Ecierge.Uno.Navigation.Navigators;

using System;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

using Ecierge.Uno.Navigation;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;

/// <summary>
/// A navigator whose region is a control of a known type.
/// </summary>
/// <typeparam name="TTarget">The type of the control of the region.</typeparam>
public abstract class Navigator<TTarget> : Navigator
    where TTarget : FrameworkElement
{
    private TTarget? _target;

    /// <summary>
    /// Gets the control of the region.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The region has no control of the type yet, as the region of a dialog that is not shown.
    /// </exception>
    public new TTarget Target
     => _target ??= base.Target as TTarget
        ?? throw new InvalidOperationException(
            $"The region '{Region.Segment.Name}' has no control of type {typeof(TTarget).Name}: {base.Target?.GetType().Name ?? "no control"}."
        );

    /// <summary>
    /// Creates a navigator.
    /// </summary>
    /// <param name="serviceProvider">The services of the scope of the region.</param>
    /// <exception cref="ArgumentNullException"><paramref name="serviceProvider"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">A service of the navigation is not registered.</exception>
    protected Navigator(IServiceProvider serviceProvider) : base(serviceProvider) { }
}

/// <summary>
/// A navigator that shows a new view in its region for every segment that it navigates to.
/// </summary>
/// <typeparam name="TTarget">The type of the control of the region.</typeparam>
public abstract class FactoryNavigator<TTarget> : Navigator<TTarget>
    where TTarget : FrameworkElement
{
    /// <summary>
    /// Creates a navigator.
    /// </summary>
    /// <param name="serviceProvider">The services of the scope of the region.</param>
    public FactoryNavigator(IServiceProvider serviceProvider) : base(serviceProvider) { }

    /// <summary>
    /// The cleanup of every view that was created with a view model that has to be disposed, and has not been
    /// unloaded or released yet. A view that is not kept by anything else is not kept by this either.
    /// </summary>
    private readonly ConditionalWeakTable<FrameworkElement, Action> viewCleanups = new();

    /// <summary>
    /// Takes the view out of the region, so that the region is empty. A navigation takes out a view that was not loaded
    /// in time, and what it recorded for the view stays as long as the view is there: the navigator tells whether the
    /// view is gone.
    /// </summary>
    /// <returns><see langword="true"/> if the view was removed, and the region shows nothing any more.</returns>
    protected abstract override bool TryClearContent();

    /// <summary>
    /// Creates the view of the request, with its view model when the segment has one.
    /// </summary>
    /// <param name="request">The request to create the view for.</param>
    /// <returns>The result with the view, or the errors if it could not be created.</returns>
    /// <exception cref="InvalidOperationException">
    /// The view, or a service that the view or its view model needs, is not registered.
    /// </exception>
    public NavigationResult CreateView(NavigationRequest request)
    {
        var viewMap = request.View;
        if (viewMap is null)
            return new NavigationResult($"The segment '{request.NameSegment.Name}' has no view");

        var view = (FrameworkElement)ServiceProvider.GetRequiredService(viewMap.View);
        var created = CreateViewModelOf(view, request, viewMap);
        if (!created.Success || !request.IsReplaced) return created;

        // The view or its view model went back or on to another page while it was created, and the region shows that by now
        ReleaseNeverLoadedView(view);
        return SupersededResult();
    }

    private NavigationResult CreateViewModelOf(FrameworkElement view, NavigationRequest request, ViewMapBase viewMap)
    {
        if (viewMap.ViewModel is { } viewModelType)
        {
            var result = Scope.CreateViewModel(request, request.Route.Data);
            if (result.Success)
            {
                var viewModel = result.Result;
                view.DataContext = viewModel;
                if (viewModel is IDisposable disposable)
                {
                    // Runs once, whichever comes first: the unloading of the view, or its release by the navigator
                    void Cleanup()
                    {
                        view.Unloaded -= Unloaded;
                        viewCleanups.Remove(view);
                        view.DataContext = null;
                        disposable.Dispose();
                    }
                    void Unloaded(object sender, RoutedEventArgs e) => Cleanup();
                    view.Unloaded += Unloaded;
                    viewCleanups.Add(view, Cleanup);
                }
                return new NavigationResult(result.Request ?? request, view);
            }
            else return result;
        }
        return new NavigationResult(request, view);
    }

    /// <summary>
    /// Releases a view that the navigator has taken out of its region, and disposes its view model, if the view was
    /// never loaded. Such a view raises no <c>Unloaded</c>, which is what releases a view that was loaded. A navigator
    /// that overrides <see cref="Navigator.TryClearContent"/> calls it with the view that it removes.
    /// </summary>
    /// <param name="view">The view that was taken out, or <see langword="null"/> if the region showed none.</param>
    protected void ReleaseNeverLoadedView(FrameworkElement? view)
    {
        if (view is { IsLoaded: false } && viewCleanups.TryGetValue(view, out var cleanup)) cleanup();
    }

    /// <summary>
    /// Gets the control that has to be loaded before the content is considered shown.
    /// </summary>
    protected virtual FrameworkElement? WaitForVisualTreeTarget => Target;

    /// <summary>
    /// Gets how long the navigation waits for <see cref="WaitForVisualTreeTarget"/> to be loaded. A control is loaded
    /// when the next layout has put it in the visual tree, so a control that is not loaded after this time never will
    /// be, for example a dialog that the platform could not show.
    /// </summary>
    protected virtual TimeSpan VisualTreeTimeout => TimeSpan.FromSeconds(5);

    /// <inheritdoc/>
    protected override async ValueTask WaitForVisualTree(CancellationToken cancellationToken)
    {
        FrameworkElement? target = WaitForVisualTreeTarget;
        if (target is null) return;
        if (!target.IsLoaded)
        {
            TaskCompletionSource tcs = new();
            void Loaded(object? s, RoutedEventArgs? e)
            {
                target.Loaded -= Loaded;
                if (!Dispatcher.TryEnqueue(DispatcherQueuePriority.Low, () => tcs.TrySetResult()))
                    tcs.TrySetResult();
            }
            target.Loaded += Loaded;
            try
            {
                await tcs.Task.WaitAsync(VisualTreeTimeout, cancellationToken);
            }
            catch (TimeoutException)
            {
                // The navigation must not wait for ever: while it is open, the history and the announcements of the
                // routes after it wait for it too
                // A busy UI thread can serve the timer before the callback of the load that has just happened
                if (!target.IsLoaded)
                {
                    Logger.LogWarning(
                        "The view of the segment '{SegmentName}' was not loaded in {Timeout}, so the navigation fails",
                        Region.Segment.Name,
                        VisualTreeTimeout
                    );
                    throw new TimeoutException($"A view of the region '{Region.Segment.Name}' was not loaded in {VisualTreeTimeout}.");
                }
            }
            finally
            {
                // A view that was replaced before it was loaded never raises Loaded: nothing may keep the handler
                target.Loaded -= Loaded;
            }
        }
    }
}

/// <summary>
/// A navigator that selects one of the items of its control for every segment that it navigates to.
/// </summary>
/// <typeparam name="TTarget">The type of the control of the region.</typeparam>
public abstract class SelectorNavigator<TTarget> : Navigator<TTarget>
    where TTarget : FrameworkElement
{
    /// <summary>
    /// The regions inside the pages of the items by the names of their segments. A selector only shows and hides the
    /// pages, so a page attaches its region once, and the region is found here when the page is shown again. The
    /// control of the region keeps it alive.
    /// </summary>
    private readonly Dictionary<string, WeakReference<Navigator>> childNavigators = new();

    /// <summary>
    /// The pages of the items that were shown, by the names of their segments. A navigation that is started on another
    /// thread reads them there, so a change replaces the dictionary.
    /// </summary>
    private ImmutableDictionary<string, ItemPage> itemPages = ImmutableDictionary<string, ItemPage>.Empty;

    /// <inheritdoc/>
    internal override ImmutableDictionary<string, ItemPage> ItemPages => itemPages;

    /// <inheritdoc/>
    internal override void RestoreShown(ImmutableDictionary<string, ItemPage> pages) => itemPages = pages;

    /// <summary>
    /// Gets the name of the segment that is selected.
    /// </summary>
    protected abstract string SelectedName { get; }

    /// <summary>
    /// Creates a navigator.
    /// </summary>
    /// <param name="serviceProvider">The services of the scope of the region.</param>
    public SelectorNavigator(IServiceProvider serviceProvider) : base(serviceProvider) { }

    /// <inheritdoc/>
    private protected override bool RemovesPage => false;

    /// <inheritdoc/>
    protected override sealed ValueTask<NavigationResult> NavigateCoreAsync(NavigationRequest request)
    {
        var shownPage = ShownPage;
        var result = SelectItem(request);
        // What handles the selection in the application can have navigated to another page of the region, which is shown now
        return new(result.Success && ShownPage != shownPage ? SupersededResult() with { IsReplaced = true } : result);
    }

    /// <inheritdoc/>
    // While an item is being selected, its name is known already and its page is not recorded yet
    internal override bool KeepsContent(NavigationRequest request)
     => SelectedName == request.NameSegment.Name && Route.LastNamedSegment?.NameSegment.Name == SelectedName;

    /// <inheritdoc/>
    internal override void AttachChildNavigator(Navigator navigator)
    {
        // A dialog is over the page that is shown, not inside the page of an item
        if (navigator is IDialogNavigator)
        {
            base.AttachChildNavigator(navigator);
            return;
        }

        var segmentName = navigator.Region.Segment.Name;
        childNavigators[segmentName] = new(navigator);
        // A hidden page can attach its region too, and so can the page under a dialog: the region is found when the item
        // is selected or the dialog is closed. It gets the route of its page now, so that what its control shows
        // already follows that route
        if (Route.LastNamedSegment?.NameSegment.Name == segmentName && ChildNavigator is not IDialogNavigator)
            base.AttachChildNavigator(navigator);
        else
            navigator.StartAt(RouteOfPage(navigator.Region.Segment));
    }

    /// <inheritdoc/>
    private protected override void OnPageRecorded()
    {
        if (Route.LastNamedSegment?.NameSegment is not { } item) return;

        // A page that gets another value is another page, also when it gets the value before back later
        var isSamePage = !itemPages.TryGetValue(item.Name, out var page) || page.Route.IsSameLocationAs(Route);
        itemPages = itemPages.SetItem(item.Name, new(Route, isSamePage ? page.Number : page.Number + 1));
    }

    /// <summary>
    /// Gets the route from the root to the page of an item as the page was shown last, with the value that it was shown
    /// for, or <see langword="null"/> if the page was not shown inside the pages that are around the selector now.
    /// </summary>
    /// <param name="item">The segment of the item.</param>
    /// <returns>The route.</returns>
    private Routing.Route? ShownRouteOf(NameSegment item)
    {
        if (Route.LastNamedSegment?.NameSegment.Name == item.Name) return Route;

        // The pages around the selector can have changed since the page of the item was shown, and then it is shown anew
        var around = RouteAround ?? Routing.Route.Empty;
        return itemPages.TryGetValue(item.Name, out var page) && around.CanAdd(item) && around.Add(item).IsPrefixOf(page.Route) ? page.Route : null;
    }

    /// <summary>
    /// Gets the route from the root to the page of an item. The selector has it for the selected item; for another one
    /// it is the route of the page around the selector followed by the item, and by the value that the page of the item
    /// was shown for last.
    /// </summary>
    /// <param name="page">The segment of the item.</param>
    /// <returns>The route.</returns>
    internal override Routing.Route RouteOfPage(NameSegment page)
    {
        // A dialog is no item: it is opened over the page of the selected one
        if (page is DialogSegment) return base.RouteOfPage(page);
        if (ShownRouteOf(page) is { } shown) return shown;

        var around = RouteAround ?? Routing.Route.Empty;
        return around.CanAdd(page) ? around.Add(page) : around;
    }

    /// <summary>
    /// Gets the route to the page of an item that the user selects. The selection gives no value, and the page still shows
    /// the one that it was shown for, so the route has that value, with the handle of its entity, and what the caller of
    /// the page gave. The pages around the selector give their data anew.
    /// </summary>
    /// <param name="item">The segment of the item.</param>
    /// <returns>The route, which starts in the region of the selector.</returns>
    internal override Routing.Route RouteOfItem(NameSegment item) => ShownRouteOf(item)?.LastPage() ?? base.RouteOfItem(item);

    /// <inheritdoc/>
    // A dialog is no item: it is opened over the page of the selected one
    internal override long NumberOfPage(NameSegment page)
     => page is DialogSegment ? ShownPage : itemPages.GetValueOrDefault(page.Name).Number;

    /// <summary>
    /// Finds the region inside the page of an item, which the selector keeps while it hides the page.
    /// </summary>
    /// <param name="item">The segment of the item.</param>
    /// <returns>The navigator of the region, or <see langword="null"/> if the page has none.</returns>
    private Navigator? RegionOfItem(NameSegment item)
     => childNavigators.TryGetValue(item.Name, out var reference)
        && reference.TryGetTarget(out var navigator)
        && !navigator.Region.IsDetached
            ? navigator
            : null;

    /// <inheritdoc/>
    private protected override Routing.Route? RouteOfKeptValue(NameSegmentNavigationRequest request) => WithMandatoryValue(ShownRouteOf(request.Segment));

    /// <inheritdoc/>
    private protected override IEnumerable<Navigator> HiddenRegions
    {
        get
        {
            foreach (var reference in childNavigators.Values)
            {
                if (reference.TryGetTarget(out var navigator) && !navigator.Region.IsDetached && !ReferenceEquals(navigator, ChildNavigator))
                    yield return navigator;
            }
        }
    }

    /// <inheritdoc/>
    private protected override Navigator? RegionOfKeptPage(NavigationRequest request) => RegionOfItem(request.NameSegment);

    /// <inheritdoc/>
    private protected override void FindChildNavigator()
    {
        if (ChildNavigator is IDialogNavigator || Route.LastNamedSegment?.NameSegment is not { } item) return;

        if (RegionOfItem(item) is { } navigator)
            TakeBackChildNavigator(navigator);
        // The page that was hidden can have attached its region while the item was selected
        else if (ChildNavigator is not null)
            ChildNavigator = null;
    }

    /// <summary>
    /// Empties the region inside the selector, which is where the pages of the items are shown. A selector that
    /// overrides this calls it before it changes anything, and leaves everything as it is when it fails.
    /// </summary>
    /// <returns><see langword="true"/> if no page of an item is shown any more.</returns>
    protected override bool TryClearContent() => ChildNavigator is not { } child || child.TryClear();

    /// <summary>
    /// Selects the item of the segment of the request.
    /// </summary>
    /// <param name="request">The request to select the item for.</param>
    /// <returns>The result of the selection.</returns>
    protected abstract NavigationResult SelectItem(NavigationRequest request);
}
