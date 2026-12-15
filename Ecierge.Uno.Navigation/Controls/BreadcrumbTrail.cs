namespace Ecierge.Uno.Navigation.Controls;

using System;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;

using Ecierge.Uno.Navigation.Navigators;
using Ecierge.Uno.Navigation.Routing;

using Microsoft.Extensions.Localization;

/// <summary>
/// What a click on a breadcrumb did.
/// </summary>
internal enum BreadcrumbOutcome
{
    /// <summary>
    /// The breadcrumb leads to the page that is shown, and the page loads its data again.
    /// </summary>
    Refreshed,

    /// <summary>
    /// The breadcrumb leads to the page that is shown, but the page cannot load its data again.
    /// </summary>
    NotRefreshable,

    /// <summary>
    /// The level of the breadcrumb was opened with its default pages.
    /// </summary>
    Navigated,

    /// <summary>
    /// The navigation to the level of the breadcrumb failed or was denied.
    /// </summary>
    NavigationFailed,

    /// <summary>
    /// There is nothing to open: the level has no page of its own below the pages that are shown, or a default page of
    /// the level needs a value that the route shown does not have.
    /// </summary>
    NothingToOpen
}

/// <summary>
/// The breadcrumbs of a route, and whether a breadcrumb bar shows them.
/// </summary>
/// <param name="Items">The breadcrumbs from the root down to the page that is shown.</param>
/// <param name="IsHidden">
/// <see langword="true"/> if the route passes through a segment that hides the breadcrumbs.
/// </param>
internal sealed record BreadcrumbTrail(ImmutableArray<NavigationBreadcrumb> Items, bool IsHidden)
{
    /// <summary>
    /// Gets the trail of no route.
    /// </summary>
    public static BreadcrumbTrail Empty { get; } = new(ImmutableArray<NavigationBreadcrumb>.Empty, false);

    /// <summary>
    /// Gets a value that tells whether a breadcrumb bar shows the trail.
    /// </summary>
    public bool IsShown => !IsHidden && !Items.IsEmpty;

    /// <summary>
    /// Builds the breadcrumbs of a route. A dialog of the route is left out: the breadcrumbs stand for the page under
    /// it.
    /// </summary>
    /// <param name="route">The route from the root to the page.</param>
    /// <param name="titleOf">Gives the text of a named segment.</param>
    /// <param name="displayNameOf">
    /// Gives the name of the entity of a data step, or <see langword="null"/> if there is none yet.
    /// </param>
    /// <returns>The trail.</returns>
    public static BreadcrumbTrail Build(
        Routing.Route route,
        Func<NameSegment, string> titleOf,
        Func<DataSegmentInstance, string?> displayNameOf
    )
    {
        route = route.WithoutDialog();
        var segments = route.Segments;
        var isHidden = segments.Any(segment =>
            segment is NameSegmentInstance { NameSegment.Breadcrumb: BreadcrumbVisibility.BarHidden }
        );
        var items = ImmutableArray.CreateBuilder<NavigationBreadcrumb>(segments.Length);
        for (var index = 0; index < segments.Length; index++)
        {
            string title;
            var isLeftOut = false;
            switch (segments[index])
            {
                case NameSegmentInstance named
                    when index + 1 < segments.Length
                         && segments[index + 1] is DataSegmentInstance data
                         && ReferenceEquals(named.NameSegment.DataSegment, data.DataSegment):
                    // The segment and its value are one level: the building, not "Building" followed by its id
                    title = displayNameOf(data) ?? titleOf(named.NameSegment);
                    isLeftOut = named.NameSegment.Breadcrumb == BreadcrumbVisibility.Hidden;
                    index++;
                    break;
                case NameSegmentInstance named:
                    title = titleOf(named.NameSegment);
                    isLeftOut = named.NameSegment.Breadcrumb == BreadcrumbVisibility.Hidden;
                    break;
                case DataSegmentInstance data:
                    title = displayNameOf(data) ?? data.Primitive;
                    break;
                default:
                    continue;
            }

            // The route of the next breadcrumb still passes through a segment that is left out
            if (!isLeftOut) items.Add(new NavigationBreadcrumb(title, route.Take(index + 1)));
        }

        return new(items.ToImmutable(), isHidden);
    }

    /// <summary>
    /// Gets the route of the page that is shown, under a dialog if one is open: the route of the last region above the
    /// first dialog. The route of the dialog is not cut back to the page, because a dialog may give its value under the
    /// name of a value of the page, and the cut would take that value from the page too.
    /// </summary>
    /// <param name="root">The root navigator of the window.</param>
    /// <returns>The route of the page; the route that is shown when no dialog is open.</returns>
    public static Routing.Route PageRouteOf(Navigator root)
    {
        var page = root;
        for (var current = root.ChildNavigator; current is not null and not IDialogNavigator; current = current.ChildNavigator)
        {
            page = current;
        }

        return page.Route;
    }

    /// <summary>
    /// Gives the text of a named segment: its title, localized when the localizer has a resource under the title;
    /// the name of the segment when it has no title.
    /// </summary>
    /// <param name="segment">The segment.</param>
    /// <param name="localizer">The localizer of the application, or <see langword="null"/> if it has none.</param>
    /// <returns>The text.</returns>
    public static string TitleOf(NameSegment segment, IStringLocalizer? localizer)
    {
        if (string.IsNullOrEmpty(segment.Title)) return segment.Name;
        if (localizer is null) return segment.Title;

        var localized = localizer[segment.Title];
        // An empty resource would leave a breadcrumb without text
        return localized.ResourceNotFound || string.IsNullOrEmpty(localized.Value) ? segment.Title : localized.Value;
    }

    /// <summary>
    /// Adds the default pages below the last step of the route of a level, so that the route ends at a page, as a route
    /// that is written as text does. The values that the default pages need are the ones of the route that is shown.
    /// </summary>
    /// <param name="level">The route of the level.</param>
    /// <param name="shown">The route that is shown.</param>
    /// <param name="serviceProvider">The services, which give the data maps.</param>
    /// <returns>
    /// The route with the default pages, or <see langword="null"/> if a default page needs a value that the route shown
    /// does not have for it.
    /// </returns>
    public static Routing.Route? WithDefaultPages(Routing.Route level, Routing.Route shown, IServiceProvider serviceProvider)
    {
        if (level.Segments.IsEmpty) return level;

        // The route shown has the values of the default pages only as far as it goes through the same pages
        var below = level.CommonPrefixLength(shown) == level.Segments.Length ? shown.Segments.Skip(level.Segments.Length) : [];
        var data = level.Data;
        foreach (var step in below.TakeWhile(step => step is DataSegmentInstance or NameSegmentInstance { NameSegment.IsDefault: true }))
        {
            if (step is DataSegmentInstance value && shown.Data.TryGetValue(value.DataSegment.Name, out var held))
                data = data.SetItem(value.DataSegment.Name, held);
        }

        // The default pages and the values that they need are added to the steps; the data comes back with the handles
        // of those values. A segment in missing needs a value that the data does not have: the steps end before the
        // value, and a route that ends there names no page, so the level cannot be opened
        var steps = level.Segments.ToList();
        var (withDefaults, missing) =
            NameSegment.AppendDefaultSegments(
                steps[^1].Segment, parent => parent.Nested.FirstOrDefault(segment => segment.IsDefault), serviceProvider, steps, data
            );
        return missing is null ? new Routing.Route(steps.ToImmutableArray(), withDefaults) { Given = NavigationData.Empty } : null;
    }

    /// <summary>
    /// Opens the level of the breadcrumb with its default pages: the pages that differ from the ones that are shown are
    /// opened, and the history gets an entry. When the page of the level is the page that is shown, the page loads its
    /// data again instead.
    /// </summary>
    /// <param name="root">The root navigator of the window.</param>
    /// <param name="breadcrumb">The breadcrumb that was clicked.</param>
    /// <param name="initiator">The object that starts the navigation.</param>
    /// <returns>What the click did.</returns>
    public static async ValueTask<BreadcrumbOutcome> OpenAsync(Navigator root, NavigationBreadcrumb breadcrumb, object initiator)
    {
        var shown = PageRouteOf(root);
        // The default pages of the level of the last breadcrumb would lead away from the pages below it that are left
        // out of the breadcrumbs, and the breadcrumb stands for the page that is shown
        if (IsLastAbovePagesLeftOut(breadcrumb.Route, shown)) return RefreshPage(root);

        if (WithDefaultPages(breadcrumb.Route, shown, root.ServiceProvider) is not { } target)
            return BreadcrumbOutcome.NothingToOpen;

        if (target.CommonPrefixLength(shown) == target.Segments.Length)
        {
            // The level is shown, but it has no default page that differs from the pages below it
            if (target.Segments.Length < shown.Segments.Length) return BreadcrumbOutcome.NothingToOpen;

            return RefreshPage(root);
        }

        var response = await root.NavigateToAsync(initiator, target).ConfigureAwait(true);
        return response.Success ? BreadcrumbOutcome.Navigated : BreadcrumbOutcome.NavigationFailed;
    }

    private static BreadcrumbOutcome RefreshPage(Navigator root)
     => root.TryRefreshPage() ? BreadcrumbOutcome.Refreshed : BreadcrumbOutcome.NotRefreshable;

    /// <summary>
    /// Tells whether a level is the last breadcrumb of the route that is shown while the route goes on below it through
    /// segments that are left out of the breadcrumbs.
    /// </summary>
    private static bool IsLastAbovePagesLeftOut(Routing.Route level, Routing.Route shown)
     => level.Segments.Length < shown.Segments.Length
        && Build(shown, static _ => string.Empty, static _ => null).Items is [.., var last]
        && last.Route.Segments.Length == level.Segments.Length
        && last.Route.CommonPrefixLength(level) == level.Segments.Length;
}
