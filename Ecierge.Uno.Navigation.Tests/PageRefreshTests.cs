namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Tests.Doubles;

/// <summary>
/// The last breadcrumb loads the data of the page that is shown again. The page takes part through
/// <see cref="IRefreshable"/>; the navigation never creates the page again.
/// </summary>
[TestClass, UnitTestCategory, NavigationTestCategory]
public class PageRefreshTests
{
    /// <summary>
    /// Creates a host whose navigators show the page as the view of the named segment.
    /// </summary>
    private static NavigationTestHost HostShowing(string segmentName, object page)
    {
        var host = TestRoutes.CreateHost(new BuildingServer());
        host.Plan.Intercept = (_, request) =>
            request is NameSegmentNavigationRequest named && named.Segment.Name == segmentName
                ? new NavigationResult(request, page)
                : null;
        return host;
    }

    [TestMethod]
    public async Task The_page_that_is_shown_must_load_its_data_again()
    {
        var page = new RefreshablePage();
        using var host = HostShowing("Details", page);
        await host.Root.NavigateRouteAsync(this, "Building/b1/Details/Floors");

        var refreshed = host.Root.TryRefreshPage();

        Assert.IsTrue(refreshed, "Expected the page around the tab that is shown to answer.");
        Assert.AreEqual(1, page.Command.Executions, "Expected the command of the page to run once.");
    }

    [TestMethod]
    public async Task A_page_without_the_contract_must_be_left_as_it_is()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Building/b1/Details/Floors");

        Assert.IsFalse(host.Root.TryRefreshPage(), "Expected nothing to load again when no page implements the contract.");
    }

    [TestMethod]
    public async Task A_page_whose_command_cannot_run_must_not_load_again()
    {
        var page = new RefreshablePage(canExecute: false);
        using var host = HostShowing("Assets", page);
        await host.Root.NavigateRouteAsync(this, "Building/b1/Assets");

        Assert.IsFalse(host.Root.TryRefreshPage(), "Expected the page to say that it cannot load again now.");
        Assert.AreEqual(0, page.Command.Executions, "Expected the command not to run.");
    }

    [TestMethod]
    public async Task A_dialog_must_not_load_again_in_place_of_the_page()
    {
        var page = new RefreshablePage();
        var dialog = new RefreshablePage();
        using var host = HostShowing("Assets", page);
        host.Plan.DialogContent = _ => dialog;
        await host.Root.NavigateRouteAsync(this, "Building/b1/Assets");
        await host.Root.LeafNavigator.NavigateRouteAsync(this, "!AddAsset");

        var refreshed = host.Root.TryRefreshPage();

        Assert.IsTrue(refreshed, "Expected the page under the dialog to answer.");
        Assert.AreEqual(1, page.Command.Executions, "Expected the page to load again.");
        Assert.AreEqual(0, dialog.Command.Executions, "Expected the dialog to be left alone.");
    }

    [TestMethod]
    public async Task A_page_that_going_back_removed_from_its_region_must_not_load_again()
    {
        var page = new RefreshablePage();
        using var host = HostShowing("Assets", page);
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        // The entry before the page has nothing below the building, so going back to it empties the region of the page
        host.Root.Journal.Record(host.Root.Journal.Current!.Route.Take(2), HistoryMode.Replace);
        var layout = host.Root.ChildNavigator!;
        await layout.NavigateRouteAsync(this, "Assets");

        await layout.GoBackAsync(this);

        Assert.IsFalse(host.Root.TryRefreshPage(), "Expected no page to answer, because the region of the page is empty.");
        Assert.AreEqual(0, page.Command.Executions, "Expected the page that is gone not to load again.");
    }

    [TestMethod]
    public async Task A_skipped_navigation_must_keep_the_page_that_is_shown()
    {
        var page = new RefreshablePage();
        using var host = TestRoutes.CreateHost(new BuildingServer());
        host.Plan.Intercept = (_, request) => request.NameSegment.Name switch
        {
            "Assets" => new NavigationResult(request, page),
            "Menu" => new NavigationResult(request, isSkipped: true),
            _ => null
        };
        await host.Root.NavigateRouteAsync(this, "Building/b1/Assets");
        await host.Root.ChildNavigator!.NavigateRouteAsync(this, "Menu");

        Assert.IsTrue(host.Root.TryRefreshPage(), "Expected the page that stayed on the screen to answer.");
        Assert.AreEqual(1, page.Command.Executions, "Expected the page that stayed on the screen to load again.");
    }

    [TestMethod]
    public async Task A_region_inside_a_dialog_must_not_load_the_page_of_the_dialog_again()
    {
        var inside = new RefreshablePage();
        using var host = NavigationTestHost.Create((views, _, routes) =>
        {
            views.Register(new ViewMap<PageView>());
            routes.Register((v, _) => [
                new NameSegment(
                    "Login",
                    v[typeof(PageView)],
                    nested: [new DialogSegment("Edit", v[typeof(PageView)], nested: [new NameSegment("Name", v[typeof(PageView)])])]
                )
            ]);
        });
        host.Plan.Intercept = (_, request) => request.NameSegment.Name == "Name" ? new NavigationResult(request, inside) : null;
        await host.Root.NavigateRouteAsync(this, "Login/!Edit/Name");

        var refreshed = host.Root.LeafNavigator.TryRefreshPage();

        Assert.IsFalse(refreshed, "Expected a region inside a dialog to find no page.");
        Assert.AreEqual(0, inside.Command.Executions, "Expected the page of the dialog to be left alone.");
    }

    [TestMethod]
    public async Task The_innermost_of_two_pages_that_can_load_again_must_answer()
    {
        var outer = new RefreshablePage();
        var inner = new RefreshablePage();
        using var host = TestRoutes.CreateHost(new BuildingServer());
        host.Plan.Intercept = (_, request) => request.NameSegment.Name switch
        {
            "Details" => new NavigationResult(request, outer),
            "Floors" => new NavigationResult(request, inner),
            _ => null
        };
        await host.Root.NavigateRouteAsync(this, "Building/b1/Details/Floors");

        Assert.IsTrue(host.Root.TryRefreshPage(), "Expected a page to answer.");
        Assert.AreEqual(1, inner.Command.Executions, "Expected the innermost page to load again.");
        Assert.AreEqual(0, outer.Command.Executions, "Expected the page around it to be left alone.");
    }
}
