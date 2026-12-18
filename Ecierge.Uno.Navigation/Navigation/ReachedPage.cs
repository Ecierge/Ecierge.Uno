namespace Ecierge.Uno.Navigation;

/// <summary>
/// The page that a navigation goes on from: what its next step creates or empties is for this page. The navigation asks
/// after every wait whether the page is still shown, before its first step as after every other one.
/// </summary>
/// <param name="navigator">
/// The navigator of the region that shows the page, or <see langword="null"/> if there is no page to go on from, as
/// before the first step at the root.
/// </param>
/// <param name="creating">
/// The navigator of the region that creates a page which the navigation is requested from, as a page that asks for a
/// dialog while it is created does, or <see langword="null"/> if no page is created. The page is not shown yet, so the
/// navigation can not go on from it, but the region can show another page instead, also one of an older navigation
/// after it showed this one, and then the navigation is given up.
/// </param>
internal sealed class ReachedPage(Navigator? navigator, Navigator? creating = null)
{
    private Navigator? navigator = navigator;
    private Navigator? creating = creating;
    private readonly NavigationAttempts.Attempt? creatingAttempt = creating?.LatestAttempt;
    private Routing.Route route = navigator?.Route ?? Routing.Route.Empty;
    private long shownPage = navigator?.ShownPage ?? 0;

    /// <summary>
    /// Gets the number that the region of the page gave it (see <see cref="Navigator.ShownPage"/>).
    /// </summary>
    public long ShownPage => shownPage;

    /// <summary>
    /// Takes the page that a step has shown. The page that was created is not asked after any more.
    /// </summary>
    /// <param name="navigator">The navigator of the region that shows the page.</param>
    /// <param name="route">The route from the root to the page.</param>
    /// <param name="shownPage">The number that the region gave the page, which the result of the step has.</param>
    public void MoveTo(Navigator navigator, Routing.Route route, long shownPage)
    {
        this.navigator = navigator;
        this.route = route;
        this.shownPage = shownPage;
        creating = null;
    }

    /// <summary>
    /// Gets a value that tells whether the page is still shown. A page that a newer navigation shows again at the same
    /// route is another page, and so is the page that another navigation shows in the region of the page that was
    /// created.
    /// </summary>
    /// <param name="isStartedOnScreen">
    /// Whether the navigation that asks was started on the screen (see <see cref="Navigator.IsShowing"/>).
    /// </param>
    /// <returns><see langword="true"/> if the page is shown, or if there is no page to go on from.</returns>
    public bool IsShown(bool isStartedOnScreen)
     => (navigator?.IsShowing(route, shownPage, isStartedOnScreen) ?? true)
        && (creatingAttempt is null || !(creating?.IsPageLost(creatingAttempt) ?? false));
}
