namespace Ecierge.Uno.Navigation;

using Ecierge.Uno.Navigation.Navigators;
using Ecierge.Uno.Navigation.Routing;

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

using CommunityToolkit.WinUI;
using Microsoft.UI.Dispatching;

public static class Navigation
{
    #region NavigationInfo

    public static readonly DependencyProperty InfoProperty =
        DependencyProperty.RegisterAttached("Info", typeof(NavigationRegion), typeof(Uno.Navigation.Navigation), new(null));

    /// <summary>
    /// Keeps the pages that a region had when it was detached (see <see cref="Navigator.ItemPages"/>) on its control, until
    /// the control gets another region.
    /// </summary>
    private static readonly DependencyProperty DetachedPagesProperty =
        DependencyProperty.RegisterAttached("DetachedPages", typeof(ImmutableDictionary<string, ItemPage>), typeof(Uno.Navigation.Navigation), new(null));

    internal static void SetNavigationRegion([NotNull] this FrameworkElement element, Regions.NavigationRegion navigationRegion) => element.SetValue(InfoProperty, navigationRegion);

    internal static void ResetNavigationRegion([NotNull] this FrameworkElement element)
    {
        var navigationRegion = element.GetNavigationRegion();
        if (navigationRegion is null) return;
        element.DispatcherQueue.EnqueueAsync(navigationRegion.Scope.DisposeAsync, DispatcherQueuePriority.Low);
        element.SetValue(InfoProperty, null);

        // The ancestors that AttachRegion marked would keep the disposed region, and an element attached under them later would take it for its parent region.
        // A mark that a later attachment replaced stays.
        foreach (var ancestor in navigationRegion.MarkedAncestors)
        {
            if (ReferenceEquals(ancestor.GetNavigationRegion(), navigationRegion))
            {
                ancestor.SetValue(InfoProperty, null);
            }
        }

        navigationRegion.MarkedAncestors = [];

        // Elements that stored the region keep it, but GetNavigationRegion ignores it from now on, so their next lookup searches again.
        navigationRegion.IsDetached = true;
        // The control goes on showing and hiding its pages, and tells the region that it gets next only the name of the one that it shows
        navigationRegion.Target?.SetValue(DetachedPagesProperty, navigationRegion.Navigator.ItemPages);
        navigationRegion.Navigator.OnRegionDetached();
    }

    /// <summary>
    /// Gets the region stored on the element, or <see langword="null"/> if there is none or it was detached.
    /// </summary>
    internal static Regions.NavigationRegion? GetNavigationRegion([NotNull] this FrameworkElement element) =>
        element.GetValue(InfoProperty) is Regions.NavigationRegion { IsDetached: false } navigationRegion ? navigationRegion : null;

    /// <summary>
    /// Finds the navigation region of the element, or else of the nearest ancestor that has one, and remembers it on
    /// the element.
    /// </summary>
    /// <exception cref="RootNavigationRegionMissingException">
    /// Neither the element nor an ancestor of it is in a navigation region.
    /// </exception>
    internal static Regions.NavigationRegion FindNavigationRegion([NotNull] this FrameworkElement element)
    {
        var navigationRegion = element.GetNavigationRegion();
        if (navigationRegion is not null) return navigationRegion;

        // The same walk as AttachRegion, so that the marks it put on the ancestors are found.
        navigationRegion = element.FindParentNavigationRegion() ?? throw new RootNavigationRegionMissingException();
        element.SetNavigationRegion(navigationRegion);
        return navigationRegion;
    }

    /// <summary>
    /// Makes the element the control of a navigation region inside the region around it. The region shows the nested
    /// segment named <paramref name="segmentName"/>; without a name it shows the segment that the region around it
    /// navigated to last.
    /// </summary>
    /// <exception cref="RootNavigationRegionMissingException">
    /// The element is not inside a navigation region.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="segmentName"/> is empty and the region around the element has not navigated to a segment yet,
    /// or no navigator is registered for the element.
    /// </exception>
    /// <exception cref="NestedSegmentMissingException">
    /// The segment of the region around the element has no nested segment named <paramref name="segmentName"/>.
    /// </exception>
    public static void AttachRegion([NotNull] this FrameworkElement element, string? segmentName = null)
    {
        var parentNavigationRegion =
            element.FindParentNavigationRegion() ??
            throw new RootNavigationRegionMissingException();

        var navigationBoundary = element.FindNavigationBoundary();

        var parentSegment = parentNavigationRegion.Segment;
        ImmutableArray<NameSegment> nestedSegments;
        string parentSegmentName;
        if (parentSegment.DataSegment is DataSegment dataSegment)
        {
            parentSegmentName = dataSegment.Name;
            nestedSegments = dataSegment.Nested;
        }
        else
        {
            parentSegmentName = parentSegment.Name;
            nestedSegments = parentSegment.Nested;
        }

        NameSegment nestedSegment;
        if (parentSegment is DialogSegment && parentNavigationRegion.Target!.GetType().IsAssignableTo(typeof(ContentDialog)))
        {
            nestedSegment = parentSegment;
        }
        else if (string.IsNullOrEmpty(segmentName))
        {
            nestedSegment = parentNavigationRegion.Navigator.Route.LastNamedSegment?.NameSegment
                ?? throw new InvalidOperationException(
                    $"The region '{parentNavigationRegion.Segment.Name}' has not navigated to a segment yet, so the segment of the nested region '{element.Name}' is unknown."
                );
        }
        else
        {
            NameSegment? foundNestedSegment = nestedSegments.FirstOrDefault(s => s.Name == segmentName);
            if (foundNestedSegment is null) throw new NestedSegmentMissingException(segmentName, parentSegmentName);
            nestedSegment = foundNestedSegment;
        }

#pragma warning disable CA2000 // Dispose objects before losing scope
        var scope = parentNavigationRegion.Scope.CreateScope(parentNavigationRegion.Navigator, nestedSegment, element, navigationBoundary);
#pragma warning restore CA2000 // Dispose objects before losing scope
        var navigationRegion = scope.Region;

        element.SetNavigationRegion(navigationRegion);
        if (navigationBoundary is not null)
        {
            // Mark the ancestors up to the boundary, so that FindNavigationRegion resolves the elements around the attached one to its region.
            // The walk is the one FindNavigationBoundary used, so it reaches the boundary.
            List<FrameworkElement> markedAncestors = [];
            for (var parent = element.GetNavigationParent(); parent is not null && parent != navigationBoundary; parent = parent.GetNavigationParent())
            {
                if (parent is FrameworkElement frameworkElement)
                {
                    frameworkElement.SetNavigationRegion(navigationRegion);
                    markedAncestors.Add(frameworkElement);
                }
            }

            // DetachRegion removes these marks again.
            navigationRegion.MarkedAncestors = markedAncestors.ToArray();
        }

        // A control that was loaded again shows what it showed before, and the new region reports that, not the route of the region around it
        var pages = element.GetValue(DetachedPagesProperty) as ImmutableDictionary<string, ItemPage>;
        element.ClearValue(DetachedPagesProperty);
        navigationRegion.Navigator.RestoreShown(pages ?? ImmutableDictionary<string, ItemPage>.Empty);
    }

    /// <summary>
    /// Detaches the region of the element, so that the navigation lookups no longer find it: the element and the
    /// ancestors that the region marked lose it, and the elements that still hold it ignore it from now on.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The scope of the region is not disposed yet: its disposal is queued on the dispatcher of the element, and
    /// <see cref="NavigationScope.DisposeAsync"/> waits a while before it disposes the services of the scope.
    /// </para>
    /// <para>
    /// The region keeps its <see cref="Regions.NavigationRegion.Target"/>, and its navigator keeps the control. A
    /// navigator that handles the events of the control, as the one of a <see cref="NavigationView"/> or of a
    /// <see cref="SelectorBar"/>, stops handling them, and the back button of a <see cref="NavigationView"/> no longer
    /// goes back in the history of the window.
    /// </para>
    /// </remarks>
    /// <param name="element">The element that the region was attached to.</param>
    public static void DetachRegion([NotNull] this FrameworkElement element)
    {
        // Before the region is looked up: a region nested below can have put its mark on the element
        if (element is NavigationView view) NavigationViewBackButton.Detach(view);
        element.ResetNavigationRegion();
    }

    #endregion NavigationInfo

    #region RootNavigator

    /// <summary>
    /// RootNavigator Attached Dependency Property
    /// </summary>
    public static readonly DependencyProperty RootNavigatorProperty =
        DependencyProperty.RegisterAttached("RootNavigator", typeof(Navigator), typeof(Navigation), new ((Navigator?)null));

    /// <summary>
    /// Gets the RootNavigator property. This dependency property
    /// indicates the window root navigator.
    /// </summary>
    /// <exception cref="RootNavigationRegionMissingException">
    /// The window of the element has no root navigator.
    /// </exception>
    internal static Navigator GetRootNavigator(FrameworkElement element)
     => (Navigator?)element.GetValue(RootNavigatorProperty)
        ?? throw new RootNavigationRegionMissingException();

    /// <summary>
    /// Sets the RootNavigator property. This dependency property
    /// indicates the window root navigator.
    /// </summary>
    internal static void SetRootNavigator(UIElement element, Navigator navigator)
     => element.SetValue(RootNavigatorProperty, navigator);

    #endregion RootNavigator

    #region CanGoBack

    /// <summary>
    /// CanGoBack Attached Dependency Property
    /// </summary>
    public static readonly DependencyProperty CanGoBackProperty =
        DependencyProperty.RegisterAttached("CanGoBack", typeof(bool), typeof(Navigation), new(false));

    /// <summary>
    /// Gets the CanGoBack property. This attached property of the content of the window tells whether the history of
    /// the window has an entry before the current one, so that a back button can be enabled by binding to it.
    /// </summary>
    /// <param name="element">The content of the window.</param>
    /// <returns><see langword="true"/> if the window can go back.</returns>
    public static bool GetCanGoBack(DependencyObject element) => (bool)element.GetValue(CanGoBackProperty);

    /// <summary>
    /// Sets the CanGoBack property.
    /// </summary>
    /// <param name="element">The content of the window.</param>
    /// <param name="value">Whether the window can go back.</param>
    internal static void SetCanGoBack(DependencyObject element, bool value) => element.SetValue(CanGoBackProperty, value);

    #endregion CanGoBack

    #region CanGoForward

    /// <summary>
    /// CanGoForward Attached Dependency Property
    /// </summary>
    public static readonly DependencyProperty CanGoForwardProperty =
        DependencyProperty.RegisterAttached("CanGoForward", typeof(bool), typeof(Navigation), new(false));

    /// <summary>
    /// Gets the CanGoForward property. This attached property of the content of the window tells whether the history
    /// of the window has an entry after the current one.
    /// </summary>
    /// <param name="element">The content of the window.</param>
    /// <returns><see langword="true"/> if the window can go forward.</returns>
    public static bool GetCanGoForward(DependencyObject element) => (bool)element.GetValue(CanGoForwardProperty);

    /// <summary>
    /// Sets the CanGoForward property.
    /// </summary>
    /// <param name="element">The content of the window.</param>
    /// <param name="value">Whether the window can go forward.</param>
    internal static void SetCanGoForward(DependencyObject element, bool value) => element.SetValue(CanGoForwardProperty, value);

    /// <summary>
    /// Keeps <see cref="CanGoBackProperty"/> and <see cref="CanGoForwardProperty"/> of the element in step with the
    /// journal. The properties change on the thread of the user interface.
    /// </summary>
    /// <param name="element">The content of the window.</param>
    /// <param name="journal">The history of the window.</param>
    /// <returns>What stops following the journal when it is disposed.</returns>
    internal static IDisposable TrackJournal([NotNull] this FrameworkElement element, NavigationJournal journal)
    {
        void Update()
        {
            SetCanGoBack(element, journal.CanGoBack);
            SetCanGoForward(element, journal.CanGoForward);
        }

        return new JournalTracking(journal, () =>
        {
            if (element.DispatcherQueue.HasThreadAccess)
                Update();
            else
                element.DispatcherQueue.TryEnqueue(Update);
        });
    }

    #endregion CanGoForward
}
