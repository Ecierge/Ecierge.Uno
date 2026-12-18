namespace Ecierge.Uno.Navigation.Regions;

using System;
using System.Diagnostics;

using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// A place of the user interface that shows one segment of a route at a time and has the navigator that changes it.
/// </summary>
/// <remarks>
/// <para>
/// A region is created together with its <see cref="NavigationScope"/> and before its <see cref="Navigator"/>, so
/// the navigator is created with its region and never has to wait for it. The region of a dialog has no
/// <see cref="Target"/> until the dialog is shown.
/// </para>
/// </remarks>
[DebuggerDisplay("{Segment.Name}")]
public sealed class NavigationRegion
{
    private Navigator? navigator;

    /// <summary>
    /// Creates a region without its navigator, which <see cref="AttachNavigator"/> gives it.
    /// </summary>
    /// <param name="scope">The scope of the services of the region.</param>
    /// <param name="parent">The region that contains this one, or <see langword="null"/> for the root region.</param>
    /// <param name="target">The control that the region shows its content in, if there is one yet.</param>
    /// <param name="root">The control that bounds the search of the regions inside it, if there is one.</param>
    internal NavigationRegion(NavigationScope scope, NavigationRegion? parent, FrameworkElement? target, FrameworkElement? root)
    {
        Scope = scope ?? throw new ArgumentNullException(nameof(scope));
        Parent = parent;
        Target = target;
        Root = root;
    }

    /// <summary>
    /// Gets the scope of the services of the region.
    /// </summary>
    public NavigationScope Scope { get; }

    /// <summary>
    /// Gets the route segment that the region was created for.
    /// </summary>
    public NameSegment Segment => Scope.Segment;

    /// <summary>
    /// Gets the region that contains this one, or <see langword="null"/> for the root region of a window.
    /// </summary>
    public NavigationRegion? Parent { get; }

    /// <summary>
    /// Gets the control that the region shows its content in, or <see langword="null"/> while it has none, as
    /// the region of a dialog that is not shown yet.
    /// </summary>
    public FrameworkElement? Target { get; internal set; }

    /// <summary>
    /// Gets the control that bounds the search of the regions inside it, or <see langword="null"/> if there is no
    /// such boundary.
    /// </summary>
    public FrameworkElement? Root { get; }

    /// <summary>
    /// Gets the navigator of the region.
    /// </summary>
    public Navigator Navigator => navigator ??= Scope.ServiceProvider.GetRequiredService<Navigator>();

    /// <summary>
    /// Gets a value that tells whether this is the root region of a window.
    /// </summary>
    public bool IsRoot => Parent is null;

    /// <summary>
    /// Gets the root region of the window that the region belongs to.
    /// </summary>
    public NavigationRegion RootRegion
    {
        get
        {
            var region = this;
            while (region.Parent is { } parent)
            {
                region = parent;
            }

            return region;
        }
    }

    /// <summary>
    /// Gets the ancestors of <see cref="Target"/> below <see cref="Root"/> that were marked with this region when it
    /// was attached, so that detaching it can remove the marks.
    /// </summary>
    internal FrameworkElement[] MarkedAncestors { get; set; } = [];

    /// <summary>
    /// Gets a value indicating whether the region was detached from its target. Elements may still hold it; the
    /// navigation lookups treat it as missing.
    /// </summary>
    internal bool IsDetached { get; set; }

    /// <summary>
    /// Sets the navigator of the region, which is created after the region.
    /// </summary>
    /// <param name="navigator">The navigator.</param>
    internal void AttachNavigator(Navigator navigator) => this.navigator = navigator;
}
