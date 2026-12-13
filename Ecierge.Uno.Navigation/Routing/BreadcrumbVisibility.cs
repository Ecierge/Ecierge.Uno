namespace Ecierge.Uno.Navigation;

/// <summary>
/// What a named segment does to the breadcrumbs of the routes that pass through it.
/// </summary>
/// <remarks>
/// The values are ordered: when several registrations of a segment are merged, the greatest value wins.
/// </remarks>
public enum BreadcrumbVisibility
{
    /// <summary>
    /// The segment is a breadcrumb.
    /// </summary>
    Visible = 0,

    /// <summary>
    /// The segment is left out of the breadcrumbs, for example the default page of a level that needs no breadcrumb of
    /// its own. The other levels of the route are shown, and the breadcrumbs after the segment still lead through it.
    /// A segment that owns a data segment is left out together with its value.
    /// </summary>
    Hidden = 1,

    /// <summary>
    /// No breadcrumbs are shown while the route passes through the segment, for example for a page that shows a web
    /// site and needs all the room.
    /// </summary>
    BarHidden = 2
}
