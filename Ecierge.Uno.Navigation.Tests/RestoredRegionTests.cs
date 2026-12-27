namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Tests.Doubles;

using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// The route of a region whose control was loaded again and still shows its page. The control tells the segment of the
/// page, and the route that its last region had tells the value that the page is shown for.
/// </summary>
[TestClass, UnitTestCategory, NavigationTestCategory]
public class RestoredRegionTests
{
    private const string RoomData = "RoomInfo";

    /// <summary>
    /// Registers a building with the pages Menu and Room, which is for a value, and with the dialog Edit, which has the
    /// page Room inside.
    /// </summary>
    private static void Register(IViewRegistryBuilder views, INavigationDataRegistryBuilder data, IRouteRegistryBuilder routes)
    {
        views.Register(new ViewMap<PageView>());
        data.Register<BuildingMap>();
        routes.Register((v, d) =>
        {
            NameSegment Room() => new("Room", v[typeof(PageView)], new DataSegment(RoomData, d[typeof(Building)]));
            return [
                new NameSegment(
                    TestRoutes.Building,
                    v[typeof(PageView)],
                    new DataSegment(
                        TestRoutes.BuildingData,
                        d[typeof(Building)],
                        true,
                        new NameSegment("Menu", v[typeof(PageView)]),
                        Room(),
                        new DialogSegment("Edit", v[typeof(PageView)], nested: [Room()])))
            ];
        });
    }

    private static NavigationTestHost CreateHost()
     => NavigationTestHost.Create(Register, services => services.AddSingleton(new BuildingServer()));

    /// <summary>
    /// Attaches a region to the page that the region of the navigator shows, as a control that is loaded again does.
    /// </summary>
    private static Navigator AttachAgain(Navigator navigator)
     => navigator.Region.Scope.CreateScope(navigator, navigator.Route.LastNamedSegment!.NameSegment, typeof(FakeNavigator)).Region.Navigator;

    private static NameSegment PageIn(Navigator region, string name) => region.Region.Segment.NestedAfterData.Single(page => page.Name == name);

    [TestMethod]
    public async Task A_region_whose_control_shows_its_page_still_must_have_the_value_and_the_entity_of_the_page()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Building/b1/Room/r1");
        var shownBefore = host.Root.ActualRoute;
        var region = AttachAgain(host.Root);

        var isRestored = region.TryRestoreShown(PageIn(region, "Room"), shownBefore);

        Assert.IsTrue(isRestored, "Expected the page that the control shows.");
        Assert.AreEqual("Building/b1/Room/r1", host.Root.ActualRoute.ToPath(), "Expected the value that the page is shown for.");
        Assert.AreSame(shownBefore.Data[RoomData], region.Route.Data[RoomData], "Expected the handle of the entity that the page shows.");
    }

    [TestMethod]
    public async Task A_region_whose_control_shows_its_page_still_must_have_the_values_that_the_pages_around_it_have_now()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Building/b1/Room/r1");
        var shownBefore = host.Root.ActualRoute;
        // Another route has handles of its own
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var region = AttachAgain(host.Root);

        region.TryRestoreShown(PageIn(region, "Room"), shownBefore);

        Assert.AreNotSame(shownBefore.Data[TestRoutes.BuildingData], host.Root.Route.Data[TestRoutes.BuildingData], "Expected the second route to have a handle of its own.");
        Assert.AreSame(host.Root.Route.Data[TestRoutes.BuildingData], region.Route.Data[TestRoutes.BuildingData], "Expected the handle of the page around the region.");
        Assert.AreSame(shownBefore.Data[RoomData], region.Route.Data[RoomData], "Expected the handle of the page itself.");
    }

    [TestMethod]
    public async Task A_region_whose_control_shows_its_page_under_a_dialog_must_restore_the_page_without_the_dialog()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        await host.Root.NavigateRouteAsync(this, "!Edit");
        var shownBefore = host.Root.ActualRoute;
        var region = AttachAgain(host.Root);

        var isRestored = region.TryRestoreShown(PageIn(region, "Menu"), shownBefore);

        Assert.AreEqual("Building/b1/Menu/!Edit", shownBefore.ToPath(), "Expected the dialog over the page before the control is loaded again.");
        Assert.IsTrue(isRestored, "Expected the page that the control shows.");
        Assert.AreEqual("Building/b1/Menu", region.Route.ToPath(), "Expected the page that the control shows, without the dialog over it, which its own navigator shows.");
    }

    [TestMethod]
    [DataRow("Building/b2/Menu", "Room", "Building/b2/Room", DisplayName = "the page around it is for another value now")]
    [DataRow("Building/b1/Menu", "Menu", "Building/b1/Menu", DisplayName = "the control shows another page")]
    public async Task A_region_whose_control_shows_something_else_must_not_get_the_value_from_before(string around, string page, string expected)
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Building/b1/Room/r1");
        var shownBefore = host.Root.ActualRoute;
        await host.Root.NavigateRouteAsync(this, around);
        var region = AttachAgain(host.Root);

        region.TryRestoreShown(PageIn(region, page), shownBefore);

        Assert.AreEqual(expected, region.Route.ToPath(), "Expected only what the control tells.");
        Assert.IsFalse(region.Route.Data.ContainsKey(RoomData), "Expected no entity of the page from before.");
    }

    [TestMethod]
    public async Task A_region_whose_control_shows_its_page_still_must_remember_what_the_caller_of_the_page_gave()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Building/b1/Room/r1", NavigationData.Empty.Add("Filter", "free"));
        var shownBefore = host.Root.ActualRoute;
        var region = AttachAgain(host.Root);

        region.TryRestoreShown(PageIn(region, "Room"), shownBefore);

        Assert.AreEqual("free", region.Route.Given["Filter"], "Expected what the caller gave, with which the history shows the page again.");
        Assert.AreEqual("free", region.Route.Data["Filter"], "Expected what the caller gave in the data of the page.");
    }

    [TestMethod]
    public async Task A_region_whose_control_shows_its_page_still_must_not_remember_what_the_caller_of_the_page_around_it_gave()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Building/b1", NavigationData.Empty.Add("Filter", "free"));
        await host.Root.LeafNavigator.NavigateRouteAsync(this, "Room/r1");
        var shownBefore = host.Root.ActualRoute;
        var region = AttachAgain(host.Root);

        region.TryRestoreShown(PageIn(region, "Room"), shownBefore);

        Assert.AreEqual("Building/b1/Room/r1", region.Route.ToPath(), "Expected the page that the control shows.");
        Assert.IsEmpty(shownBefore.Given, "Expected the page to be shown without data of its caller.");
        Assert.IsEmpty(region.Route.Given, "Expected the page to remember nothing that was given for the page around it.");
    }

    [TestMethod]
    public async Task A_region_inside_a_dialog_must_remember_what_the_caller_of_the_dialog_gave()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        await host.Root.NavigateRouteAsync(this, "!Edit", NavigationData.Empty.Add("Filter", "free"));
        await host.Root.LeafNavigator.NavigateRouteAsync(this, "Room/r1", NavigationData.Empty.Add("Filter", "let"));
        var dialog = host.Root.LeafNavigator.Parent!;
        var shownBefore = host.Root.ActualRoute;
        var region = AttachAgain(dialog);

        region.TryRestoreShown(PageIn(region, "Room"), shownBefore);

        Assert.AreEqual("Building/b1/Menu/!Edit/Room/r1", region.Route.ToPath(), "Expected the page inside the dialog.");
        Assert.AreEqual("free", region.Route.Given["Filter"], "Expected what the caller of the dialog gave.");
    }

    [TestMethod]
    public async Task A_selector_whose_region_around_is_attached_again_too_must_restore_its_page()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Building/b1/Details/Floors");
        var shownBefore = host.Root.ActualRoute;
        var outer = AttachAgain(host.Root); // the control of this region still shows Details
        var details = PageIn(outer, "Details");
        var inner = outer.Region.Scope.CreateScope(outer, details, typeof(FakeNavigator)).Region.Navigator;
        var isRestored = inner.TryRestoreShown(details.Nested.Single(page => page.Name == "Floors"), shownBefore);
        Assert.IsTrue(isRestored);                                                     // actual: false
        Assert.AreEqual("Building/b1/Details/Floors", host.Root.ActualRoute.ToPath()); // actual: Building/b1
    }
}
