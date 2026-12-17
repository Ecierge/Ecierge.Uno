namespace Ecierge.Uno.Navigation;

/// <summary>
/// The page that a navigation goes on from: what its next step creates or empties is for this page. The navigation asks
/// after every wait whether the page is still shown, before its first step as after every other one.
/// </summary>
/// <param name="navigator">
/// The navigator of the region that shows the page, or <see langword="null"/> if there is no page to go on from, as
/// before the first step at the root.
/// </param>
internal sealed class ReachedPage(Navigator? navigator)
{
    private Navigator? navigator = navigator;
    private Routing.Route route = navigator?.Route ?? Routing.Route.Empty;

    /// <summary>
    /// Takes the page that a step has shown.
    /// </summary>
    /// <param name="navigator">The navigator of the region that shows the page.</param>
    /// <param name="route">The route from the root to the page.</param>
    public void MoveTo(Navigator navigator, Routing.Route route)
    {
        this.navigator = navigator;
        this.route = route;
    }

    /// <summary>
    /// Gets a value that tells whether the page is still shown.
    /// </summary>
    /// <param name="isStartedOnScreen">
    /// Whether the navigation that asks was started on the screen (see <see cref="Navigator.IsShowing"/>).
    /// </param>
    /// <returns><see langword="true"/> if the page is shown, or if there is no page to go on from.</returns>
    public bool IsShown(bool isStartedOnScreen) => navigator?.IsShowing(route, isStartedOnScreen) ?? true;
}
