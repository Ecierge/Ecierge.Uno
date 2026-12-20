namespace Ecierge.Uno.Navigation;

/// <summary>
/// The page of an item of a selector as it was shown last. A page that is hidden still shows the value that it was shown
/// for.
/// </summary>
/// <param name="Route">The route from the root to the page.</param>
/// <param name="Number">The number of the page, which changes when the item is shown for another route.</param>
internal readonly record struct ItemPage(Routing.Route Route, long Number);
