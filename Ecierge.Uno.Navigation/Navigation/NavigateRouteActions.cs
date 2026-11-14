namespace Ecierge.Uno.Navigation;

using Microsoft.Xaml.Interactivity;

public abstract partial class NavigateRouteActionBase : DependencyObject
{
    protected Regions.NavigationRegion? navigationRegion;

    #region Route

    /// <summary>
    /// Route Dependency Property
    /// </summary>
    public static readonly DependencyProperty RouteProperty =
        DependencyProperty.Register(nameof(Route), typeof(string), typeof(NavigateRouteActionBase),
            new((string?)null));

    /// <summary>
    /// Gets or sets the Route property. This dependency property
    /// indicates the route to navigate to.
    /// </summary>
    public string? Route
    {
        get { return (string?)GetValue(RouteProperty); }
        set { SetValue(RouteProperty, value); }
    }

    #endregion

    #region NavigationData

    /// <summary>
    /// NavigationData Dependency Property
    /// </summary>
    public static readonly DependencyProperty NavigationDataProperty =
        DependencyProperty.Register(nameof(NavigationData), typeof(INavigationData), typeof(NavigateRouteActionBase),
            new((INavigationData?)null));

    /// <summary>
    /// Gets or sets the NavigationData property. This dependency property
    /// indicates the route navigation data.
    /// </summary>
    public INavigationData? NavigationData
    {
        get { return (INavigationData?)GetValue(NavigationDataProperty); }
        set { SetValue(NavigationDataProperty, value); }
    }

    #endregion
}

public partial class NavigateRootRouteAction : NavigateRouteActionBase, IAction
{
    /// <summary>
    /// Navigates to the route through the root navigator of the window.
    /// </summary>
    /// <exception cref="NavigationRegionMissingException">The sender is not in a navigation region.</exception>
    public object? Execute(object sender, object parameter)
    {
        if (navigationRegion is null or { IsDetached: true } && sender is FrameworkElement element)
        {
            navigationRegion = element.FindNavigationRegion();
            if (navigationRegion is null) throw new NavigationRegionMissingException(element);
        }
        if (navigationRegion is not null)
        {
            var navigator = navigationRegion.Navigator;
            return NavigationActionLog.Run(nameof(NavigateRootRouteAction), navigator, Route, () => navigator.RootNavigator.NavigateRouteAsync(sender, Route!, NavigationData));
        }
        return null;
    }
}

public abstract partial class NavigateTargetRouteActionBase : NavigateRouteActionBase
{

    #region TargetElement

    /// <summary>
    /// Identifies the <see cref="TargetElement"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty TargetElementProperty =
        DependencyProperty.Register(nameof(TargetElement), typeof(FrameworkElement), typeof(NavigateTargetRouteActionBase), new((FrameworkElement?)null));
    /// <summary>
    /// Gets or sets the Target property. This dependency property
    /// indicates the FrameworkElement that has a navigation region.
    /// </summary>
    public FrameworkElement? TargetElement
    {
        get { return (FrameworkElement?)GetValue(TargetElementProperty); }
        set { SetValue(TargetElementProperty, value); }
    }

#endregion
}

public partial class NavigateLocalRouteAction : NavigateTargetRouteActionBase, IAction
{
    /// <summary>
    /// Navigates to the route through the navigator of the region of the target element, or of the sender when no
    /// target is set.
    /// </summary>
    /// <exception cref="NavigationRegionMissingException">
    /// The target element, or the sender, is not in a navigation region.
    /// </exception>
    public object? Execute(object sender, object parameter)
    {
        var target = TargetElement ?? sender;

        if (navigationRegion is null or { IsDetached: true } && target is FrameworkElement element)
        {
            navigationRegion = element.FindNavigationRegion();
            if (navigationRegion is null) throw new NavigationRegionMissingException(element);
        }
        if (navigationRegion is not null)
        {
            var navigator = navigationRegion.Navigator;
            return NavigationActionLog.Run(nameof(NavigateLocalRouteAction), navigator, Route, () => navigator.NavigateRouteAsync(sender, Route!, NavigationData));
        }
        return null;
    }
}

public partial class NavigateNestedRouteAction : NavigateTargetRouteActionBase, IAction
{
    /// <summary>
    /// Navigates to the route through the navigator of the region inside the region of the target element, or of the
    /// sender when no target is set.
    /// </summary>
    /// <remarks>
    /// <para>
    /// An element of a page belongs to the innermost region that the page declares, such as its tabs, and the region
    /// of the tabs has no region inside it. Such an element navigates in its own region with
    /// <see cref="NavigateLocalRouteAction"/>; this action is for an element outside the region that it navigates in,
    /// such as one in the shell. A failure is logged, because nobody awaits what an action returns.
    /// </para>
    /// </remarks>
    /// <exception cref="NavigationRegionMissingException">
    /// The target element, or the sender, is not in a navigation region.
    /// </exception>
    /// <exception cref="InvalidOperationException">The region has no region inside it.</exception>
    public object? Execute(object sender, object parameter)
    {
        var target = TargetElement ?? sender;
        if (navigationRegion is null or { IsDetached: true } && target is FrameworkElement element)
        {
            navigationRegion = element.FindNavigationRegion();
            if (navigationRegion is null) throw new NavigationRegionMissingException(element);
        }
        if (navigationRegion is not null)
        {
            var navigator = navigationRegion.Navigator;
            return NavigationActionLog.Run(nameof(NavigateNestedRouteAction), navigator, Route, () => navigator.RequireChildNavigator().NavigateRouteAsync(sender, Route!, NavigationData));
        }
        return null;
    }
}
