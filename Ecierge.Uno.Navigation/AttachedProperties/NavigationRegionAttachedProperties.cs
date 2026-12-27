namespace Ecierge.Uno.Navigation;

using System.Diagnostics.CodeAnalysis;

public static class NavigationRegion
{
    #region Attach

    /// <summary>
    /// Attach Attached Dependency Property
    /// </summary>
    public static readonly DependencyProperty AttachProperty =
        DependencyProperty.RegisterAttached("Attach", typeof(bool), typeof(NavigationRegion), new(false, OnAttachChanged));

    /// <summary>
    /// Gets the Attach property. This dependency property
    /// indicates the name of segment for navigation within it.
    /// </summary>
    public static bool GetAttach(FrameworkElement element) => (bool)element.GetValue(AttachProperty);

    /// <summary>
    /// Sets the Attach property. This dependency property
    /// indicates the name of segment for navigation within it.
    /// </summary>
    public static void SetAttach(FrameworkElement element, bool value) => element.SetValue(AttachProperty, value);

    /// <summary>
    /// Handles changes to the Attach property.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The element has the AttachForSegmentName property set, and the two properties exclude each other.
    /// </exception>
    private static void OnAttachChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (GetAttachForSegmentName((d as FrameworkElement)!) is not null)
            throw new InvalidOperationException("Cannot set AttachForSegmentName and Attach properties at the same time.");

        if (d is FrameworkElement element) FollowLoading(element);
    }

    #endregion Attach

    #region AttachForSegmentName

    /// <summary>
    /// AttachForSegmentName Attach Dependency Property
    /// </summary>
    public static readonly DependencyProperty AttachForSegmentNameProperty =
        DependencyProperty.RegisterAttached("AttachForSegmentName", typeof(string), typeof(NavigationRegion), new((string?)null, OnAttachForSegmentNameChanged));

    /// <summary>
    /// Gets the AttachForSegmentName property. This dependency property
    /// indicates the name of segment for navigation within it.
    /// </summary>
    public static string? GetAttachForSegmentName(FrameworkElement element) => (string?)element.GetValue(AttachForSegmentNameProperty);

    /// <summary>
    /// Sets the AttachForSegmentName property. This dependency property
    /// indicates the name of segment for navigation within it.
    /// </summary>
    public static void SetAttachForSegmentName(FrameworkElement element, string? value) => element.SetValue(AttachForSegmentNameProperty, value);

    /// <summary>
    /// Handles changes to the AttachForSegmentName property.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The element has the Attach property set, and the two properties exclude each other.
    /// </exception>
    private static void OnAttachForSegmentNameChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (GetAttach((d as FrameworkElement)!))
            throw new InvalidOperationException("Cannot set AttachForSegmentName and Attach properties at the same time.");

        if (d is FrameworkElement element) FollowLoading(element);
    }

    #endregion AttachForSegmentName

    #region Loading

    /// <summary>
    /// Attaches the region that <see cref="AttachProperty"/> or <see cref="AttachForSegmentNameProperty"/> asks for in
    /// place of the region that the element has, and keeps it attached while the element is loaded: an element that
    /// leaves the visual tree and comes back gets a region again.
    /// </summary>
    /// <param name="element">The element whose property changed.</param>
    private static void FollowLoading(FrameworkElement element)
    {
        element.Loaded -= OnRegionElementLoaded;
        element.Unloaded -= OnRegionElementUnloaded;

        // The region of the old segment marked the ancestors, so the new one would be nested inside it
        DetachOwnRegion(element);
        if (!AsksForRegion(element)) return;

        if (element.IsLoaded) AttachRequestedRegion(element);
        element.Loaded += OnRegionElementLoaded;
        element.Unloaded += OnRegionElementUnloaded;
    }

    private static void OnRegionElementLoaded(object sender, RoutedEventArgs e) => AttachInPlace((FrameworkElement)sender);

    /// <summary>
    /// Gives an element that asks for a region one inside the region around it, unless it has that one already. The
    /// elements around it that ask for a region get theirs first: in a tree that is loaded again, the event reaches the
    /// elements from the inside out.
    /// </summary>
    /// <param name="element">The element.</param>
    private static void AttachInPlace(FrameworkElement element)
    {
        for (var parent = element.GetNavigationParent(); parent is not null; parent = parent.GetNavigationParent())
        {
            if (parent is FrameworkElement outer && AsksForRegion(outer))
            {
                // The call for the outer element does the same for the elements around that one
                AttachInPlace(outer);
                break;
            }
        }

        // WinUI raises the event again for an element that is put back before its late Unloaded, which keeps its region
        // unless it was put inside another region
        if (HasRegionOfAnotherPlace(element)) element.DetachRegion();
        if (!HasOwnRegion(element)) AttachRequestedRegion(element);
    }

    private static void OnRegionElementUnloaded(object sender, RoutedEventArgs e)
    {
        var element = (FrameworkElement)sender;
        // WinUI raises the event late: an element that was taken out of the tree and put back is loaded already
        if (!element.IsLoaded) DetachOwnRegion(element);
    }

    private static bool AsksForRegion(FrameworkElement element) => GetAttach(element) || GetAttachForSegmentName(element) is not null;

    private static void AttachRequestedRegion(FrameworkElement element)
    {
        if (GetAttachForSegmentName(element) is { } segmentName) element.AttachRegion(segmentName);
        else element.AttachRegion();
    }

    /// <summary>
    /// Detaches the region of the element, if the element is the control of it. The element can also hold the region
    /// of an ancestor that a lookup has found, which is not its own.
    /// </summary>
    /// <param name="element">The element.</param>
    private static void DetachOwnRegion(FrameworkElement element)
    {
        if (HasOwnRegion(element)) element.DetachRegion();
    }

    private static bool HasOwnRegion(FrameworkElement element) => ReferenceEquals(element.GetNavigationRegion()?.Target, element);

    /// <summary>
    /// Tells whether the element has a region of its own that was attached inside another region than the one that is
    /// around the element now.
    /// </summary>
    /// <param name="element">The element.</param>
    private static bool HasRegionOfAnotherPlace(FrameworkElement element)
     => element.GetNavigationRegion() is { } region
        && ReferenceEquals(region.Target, element)
        // The region marked ancestors of the element, which are not the region around it
        && element.FindParentNavigationRegion(except: region) is { } around
        && !ReferenceEquals(around, region.Parent);

    #endregion Loading

    #region IsBoundary

    /// <summary>
    /// IsBoundary Attached Dependency Property
    /// </summary>
    public static readonly DependencyProperty IsBoundaryProperty =
        DependencyProperty.RegisterAttached("IsBoundary", typeof(bool), typeof(NavigationRegion), new ((bool)false));

    /// <summary>
    /// Gets the IsBoundary property. This dependency property
    /// indicates if current element is navigation boundary.
    /// </summary>
    public static bool GetIsBoundary(DependencyObject d) => (bool)d.GetValue(IsBoundaryProperty);

    /// <summary>
    /// Sets the IsBoundary property. This dependency property
    /// indicates if current element is navigation boundary.
    /// </summary>
    public static void SetIsBoundary(DependencyObject d, bool value) => d.SetValue(IsBoundaryProperty, value);

    #endregion

    #region NestedSegmentName

    /// <summary>
    /// NestedSegmentName Attached Dependency Property
    /// </summary>
    public static readonly DependencyProperty NestedSegmentNameProperty =
        DependencyProperty.RegisterAttached("NestedSegmentName", typeof(string), typeof(NavigationRegion), new(null));

    /// <summary>
    /// Gets the NestedSegmentName property. This dependency property
    /// indicates the name of navigated nested route segment.
    /// </summary>
    public static string? GetNestedSegmentName([NotNull] this FrameworkElement element) => (string?)element.GetValue(NestedSegmentNameProperty);

    /// <summary>
    /// Sets the NestedSegmentName property. This dependency property
    /// indicates the name of navigated nested route segment.
    /// </summary>
    public static void SetNestedSegmentName([NotNull] this FrameworkElement element, string value) => element.SetValue(NestedSegmentNameProperty, value);

    /// <summary>
    /// Clears the NestedSegmentName property. This dependency property
    /// indicates the name of navigated nested route segment.
    /// </summary>
    public static void ClearNestedSegmentName([NotNull] this FrameworkElement element) => element.ClearValue(NestedSegmentNameProperty);

    #endregion NestedSegmentName

    #region NavigatorType

    /// <summary>
    /// NavigatorType Attached Dependency Property
    /// </summary>
    // DependencyProperty.RegisterAttached with typeof(Type) causes IL2111 because Type.TypeInitializer has DAM annotations.
    // This is a known trimmer false-positive for WinUI DependencyProperty registration.
    [UnconditionalSuppressMessage("Trimming", "IL2111",
        Justification = "DependencyProperty.RegisterAttached with typeof(Type) is a known IL2111 false-positive; the Type metadata itself is not accessed at runtime.")]
    public static readonly DependencyProperty NavigatorTypeProperty =
        DependencyProperty.RegisterAttached("NavigatorType", typeof(Type), typeof(NavigationRegion), new(null));

    /// <summary>
    /// Gets the NavigatorType property. This dependency property
    /// indicates the navigator type used.
    /// </summary>
    public static Type? GetNavigatorType([NotNull] this FrameworkElement element) => (Type)element.GetValue(NavigatorTypeProperty);

    /// <summary>
    /// Sets the NavigatorType property. This dependency property
    /// indicates the navigator type used.
    /// </summary>
    public static void SetNavigatorType([NotNull] this FrameworkElement element, Type value) => element.SetValue(NavigatorTypeProperty, value);

    #endregion NavigatorType

    #region ItemSelectorType

    /// <summary>
    /// ItemSelectorType Attached Dependency Property
    /// </summary>
    // DependencyProperty.RegisterAttached with typeof(Type) causes IL2111 because Type.TypeInitializer has DAM annotations.
    // This is a known trimmer false-positive for WinUI DependencyProperty registration.
    [UnconditionalSuppressMessage("Trimming", "IL2111",
        Justification = "DependencyProperty.RegisterAttached with typeof(Type) is a known IL2111 false-positive; the Type metadata itself is not accessed at runtime.")]
    public static readonly DependencyProperty ItemSelectorTypeProperty =
        DependencyProperty.RegisterAttached("ItemSelectorType", typeof(Type), typeof(NavigationRegion), new((Type?)null));

    /// <summary>
    /// Gets the ItemSelectorType property. This dependency property
    /// indicates the item selector type used to select an item if navigated from code.
    /// </summary>
    public static Type? GetItemSelectorType(DependencyObject d) => (Type?)d.GetValue(ItemSelectorTypeProperty);

    /// <summary>
    /// Sets the ItemSelectorType property. This dependency property
    /// indicates the item selector type used to select an item if navigated from code.
    /// </summary>
    public static void SetItemSelectorType(DependencyObject d, Type value) => d.SetValue(ItemSelectorTypeProperty, value);

    #endregion ItemSelectorType
}
