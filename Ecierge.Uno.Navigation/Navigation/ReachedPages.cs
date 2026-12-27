namespace Ecierge.Uno.Navigation;

using System.Collections.Immutable;

using Ecierge.Uno.Navigation.Navigators;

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
    /// <param name="Hidden">
    /// The segment of a page that counts for as long as its region has it, also when a selector hides it or shows it again,
    /// and then the number is that of <see cref="Navigator.NumberOfPage"/>; or <see langword="null"/> for a page that counts
    /// while it is shown.
    /// </param>
    /// <param name="Dialog">
    /// The navigator of the dialog over the page that the navigation is in, or <see langword="null"/> if it is in the page
    /// itself. The page stays when the dialog is closed, and everything in the dialog is gone.
    /// </param>
    private readonly record struct Page(Navigator Region, Routing.Route Route, long Number, NameSegment? Hidden = null, Navigator? Dialog = null)
    {
        /// <summary>
        /// Gets a value that tells whether the region still has the page, with the dialog that the navigation is in.
        /// </summary>
        public bool IsThere
         => (Dialog is null || ReferenceEquals(Region.ChildNavigator, Dialog))
            && (Hidden is null ? Region.IsShowing(Route, Number) : Region.HasPage(Hidden, Route, Number));
    }

    private readonly NavigationAttempts.Attempt? creatingAttempt;
    private readonly Navigator? creating;

    /// <summary>
    /// The pages, the innermost last. A step replaces the array, because a listener of the regions can read it on the
    /// thread of the user interface meanwhile.
    /// </summary>
    private ImmutableArray<Page> pages;

    /// <summary>
    /// Takes the page that a region shows, which the first step of a navigation goes on from. A navigation that is
    /// started on the screen goes on from the pages around it too: a selector around any of them can show another page and
    /// go back to this one, which has the region of the navigation again.
    /// </summary>
    /// <param name="navigator">
    /// The navigator of the region that shows the page, or <see langword="null"/> if there is no page to go on from, as
    /// before the first step at the root.
    /// </param>
    /// <param name="isStartedOnScreen">
    /// Whether the navigation is started on the screen, so that it is given up when its page leaves the screen. A
    /// navigation that is started in a page that is hidden or covered by a dialog goes on there, for as long as the pages
    /// around it have it.
    /// </param>
    public ReachedPages(Navigator? navigator, bool isStartedOnScreen) : this(PagesTo(navigator, isStartedOnScreen), isStartedOnScreen) { }

    private ReachedPages(ImmutableArray<Page> pages, bool isStartedOnScreen, Navigator? creating = null)
    {
        this.pages = pages;
        IsStartedOnScreen = isStartedOnScreen;
        this.creating = creating;
        creatingAttempt = creating?.LatestAttempt;
    }

    private static ImmutableArray<Page> PagesTo(Navigator? navigator, bool isStartedOnScreen)
     => navigator is null
        ? []
        : PagesAround(navigator, isStartedOnScreen).Add(new(navigator, navigator.Route, navigator.ShownPage));

    private static ImmutableArray<Page> PagesAround(Navigator region, bool isStartedOnScreen)
    {
        if (isStartedOnScreen) return PagesTo(region.Parent, isStartedOnScreen);

        // Any of the pages around can be the hidden one, and any of them can be hidden and shown again
        var around = ImmutableArray.CreateBuilder<Page>();
        for (var current = region; current is { Parent: { } parent, RouteAround: { } route }; current = parent)
        {
            var page = current.Region.Segment;
            around.Insert(0, new(parent, route, parent.NumberOfPage(page), Hidden: page, Dialog: current is IDialogNavigator ? current : null));
        }

        return around.ToImmutable();
    }

    /// <summary>
    /// Takes the page that a region is in, which the first step of a navigation that starts in the region goes on from,
    /// and the pages around it. A page that is hidden or covered by a dialog when the navigation starts can be shown and
    /// hidden again: the navigation is given up only when another page or value replaces it or a page around it, or when a
    /// dialog that it is in is closed.
    /// </summary>
    /// <param name="region">The navigator of the region that the navigation starts in.</param>
    /// <param name="creating">
    /// The navigator of the region that creates a page which the navigation is requested from, as a page that asks for a
    /// dialog while it is created does, or <see langword="null"/> if no page is created. The page is not shown yet, so the
    /// navigation can not go on from it, but the region can show another page instead, also one of an older navigation
    /// after it showed this one, and then the navigation is given up.
    /// </param>
    /// <returns>The pages that the navigation goes on from.</returns>
    public static ReachedPages Around(Navigator region, Navigator? creating = null)
    {
        var isOnScreen = region.IsOnScreen;
        return new(PagesAround(region, isOnScreen), isOnScreen, creating);
    }

    /// <summary>
    /// Gets a value that tells whether the navigation was started on the screen.
    /// </summary>
    public bool IsStartedOnScreen { get; }

    /// <summary>
    /// Takes the page that a step has shown, which is inside the ones that the navigation went on from before. The page
    /// that was created is not one of them, as it was not shown when the navigation started, and it is still asked after:
    /// a dialog that the navigation opened over it is closed with it.
    /// </summary>
    /// <param name="navigator">The navigator of the region that shows the page.</param>
    /// <param name="route">The route from the root to the page.</param>
    /// <param name="shownPage">The number that the region gave the page, which the result of the step has.</param>
    public void MoveTo(Navigator navigator, Routing.Route route, long shownPage)
    {
        pages = pages.Add(new(navigator, route, shownPage));
    }

    /// <summary>
    /// Gets a value that tells whether the pages are still shown, on the screen if the navigation was started there. A
    /// page that a newer navigation shows again at the same route is another page, also when a selector shows it with the
    /// region that it had, and so is the page that another navigation shows in the region of the page that was created.
    /// It is <see langword="true"/> if there is no page to go on from.
    /// </summary>
    public bool IsShown => AreShown(pages) && !IsCreatedPageLost;

    /// <summary>
    /// Gets a value that tells whether the region of the page that was created shows another page now, or will never show
    /// that page.
    /// </summary>
    private bool IsCreatedPageLost => creatingAttempt is not null && (creating?.IsPageLost(creatingAttempt) ?? false);

    /// <summary>
    /// Tells whether the pages under a dialog that the navigation has opened are still shown, as <see cref="IsShown"/> does
    /// for all the pages. They are when the user has closed the dialog, and are not when a newer navigation has closed it to
    /// replace one of them. The page that was created and that the dialog opened over is one of them too, although the
    /// navigation did not reach it.
    /// </summary>
    /// <param name="dialog">The navigator of the dialog.</param>
    /// <returns><see langword="true"/> if the pages that the navigation reached before the dialog are still shown.</returns>
    public bool IsShownUnder(Navigator dialog)
     => AreShown([.. pages.TakeWhile(page => !ReferenceEquals(page.Region, dialog))]) && !IsCreatedPageLost;

    private bool AreShown(ImmutableArray<Page> reached)
     => reached.All(page => page.IsThere) && (!IsStartedOnScreen || reached.IsEmpty || reached[^1].Region.IsOnScreen);
}
