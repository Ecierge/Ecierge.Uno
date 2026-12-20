namespace Ecierge.Uno.Navigation;

using System.Collections.Immutable;

/// <summary>
/// The pages that a navigation goes on from: what its next step creates or empties is for the last one, and the others
/// are around it. The navigation asks after every wait whether they are still shown, before its first step as after
/// every other one.
/// </summary>
internal sealed class ReachedPages
{
    /// <summary>
    /// A page as its region had it when the navigation reached it.
    /// </summary>
    /// <param name="Region">The navigator of the region that shows the page.</param>
    /// <param name="Route">The route from the root to the page.</param>
    /// <param name="Number">The number that the region gave the page (see <see cref="Navigator.ShownPage"/>).</param>
    private readonly record struct Page(Navigator Region, Routing.Route Route, long Number);

    private readonly NavigationAttempts.Attempt? creatingAttempt;
    private Navigator? creating;

    /// <summary>
    /// The pages, the innermost last. A step replaces the array, because a listener of the regions can read it on the
    /// thread of the user interface meanwhile.
    /// </summary>
    private ImmutableArray<Page> pages;

    /// <summary>
    /// Takes the page that the first step of a navigation goes on from. A navigation that is started on the screen goes
    /// on from the pages around it too: a selector around any of them can show another page and go back to this one, which
    /// has the region of the navigation again.
    /// </summary>
    /// <param name="navigator">
    /// The navigator of the region that shows the page, or <see langword="null"/> if there is no page to go on from, as
    /// before the first step at the root.
    /// </param>
    /// <param name="isStartedOnScreen">
    /// Whether the navigation is started on the screen, so that it is given up when its page leaves the screen. A
    /// navigation that is started in a page that is hidden or covered by a dialog goes on there.
    /// </param>
    /// <param name="creating">
    /// The navigator of the region that creates a page which the navigation is requested from, as a page that asks for a
    /// dialog while it is created does, or <see langword="null"/> if no page is created. The page is not shown yet, so the
    /// navigation can not go on from it, but the region can show another page instead, also one of an older navigation
    /// after it showed this one, and then the navigation is given up.
    /// </param>
    public ReachedPages(Navigator? navigator, bool isStartedOnScreen, Navigator? creating = null)
    {
        IsStartedOnScreen = isStartedOnScreen;
        this.creating = creating;
        creatingAttempt = creating?.LatestAttempt;

        var reached = ImmutableArray.CreateBuilder<Page>();
        for (var region = navigator; region is not null; region = isStartedOnScreen ? region.Parent : null)
        {
            reached.Insert(0, new(region, region.Route, region.ShownPage));
        }

        pages = reached.ToImmutable();
    }

    /// <summary>
    /// Gets a value that tells whether the navigation was started on the screen.
    /// </summary>
    public bool IsStartedOnScreen { get; }

    /// <summary>
    /// Takes the page that a step has shown, which is inside the ones that the navigation went on from before. The page
    /// that was created is not asked after any more.
    /// </summary>
    /// <param name="navigator">The navigator of the region that shows the page.</param>
    /// <param name="route">The route from the root to the page.</param>
    /// <param name="shownPage">The number that the region gave the page, which the result of the step has.</param>
    public void MoveTo(Navigator navigator, Routing.Route route, long shownPage)
    {
        pages = pages.Add(new(navigator, route, shownPage));
        creating = null;
    }

    /// <summary>
    /// Gets a value that tells whether the pages are still shown, on the screen if the navigation was started there. A
    /// page that a newer navigation shows again at the same route is another page, also when a selector shows it with the
    /// region that it had, and so is the page that another navigation shows in the region of the page that was created.
    /// It is <see langword="true"/> if there is no page to go on from.
    /// </summary>
    public bool IsShown
    {
        get
        {
            var reached = pages;
            return reached.All(page => page.Region.IsShowing(page.Route, page.Number))
                && (!IsStartedOnScreen || reached.IsEmpty || reached[^1].Region.IsOnScreen)
                && (creatingAttempt is null || !(creating?.IsPageLost(creatingAttempt) ?? false));
        }
    }
}
