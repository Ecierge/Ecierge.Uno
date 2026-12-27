namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Tests.Doubles;

using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// What a selector shows when the user selects one of its items: the page of the item with its default pages, or the
/// pages that an item which was selected before still has.
/// </summary>
[TestClass, UnitTestCategory, NavigationTestCategory]
public class SelectorNavigationTests
{
    private static string[] Paths(NavigationTestHost host) => host.Root.Journal.Entries.Select(e => e.Path).ToArray();

    /// <summary>
    /// Opens Shell/Home, where Shell is a selector with the items Home, Building pages with a default tab and a page
    /// whose default page needs data.
    /// </summary>
    private static async Task<(NavigationTestHost Host, FakeSelectorNavigator Selector)> OpenSelector()
    {
        var host = NavigationTestHost.Create((views, data, routes) =>
        {
            views.Register(new ViewMap<PageView>());
            routes.Register((v, _) => [
                new DialogSegment("Help", v[typeof(PageView)]),
                new NameSegment(
                    "Shell",
                    v[typeof(PageView)],
                    nested:
                    [
                        new NameSegment("Home", v[typeof(PageView)]),
                        new NameSegment(
                            "Reports",
                            v[typeof(PageView)],
                            nested:
                            [
                                new NameSegment(
                                    "Costs",
                                    v[typeof(PageView)],
                                    isDefault: true,
                                    nested: [new NameSegment("Chart", v[typeof(PageView)], isDefault: true)]),
                                new NameSegment("Visits", v[typeof(PageView)])
                            ]),
                        new NameSegment(
                            "Orders",
                            v[typeof(PageView)],
                            nested: [new NameSegment("Order", v[typeof(PageView)], new DataSegment("OrderNumber", null)) { IsDefault = true }])
                    ])
            ]);
        });
        host.Plan.ChildNavigatorType = segment => segment.Name switch
        {
            "Shell" => typeof(FakeSelectorNavigator),
            _ => segment.Nested.Length > 0 ? typeof(FakeNavigator) : null
        };
        await host.Root.NavigateRouteAsync(typeof(SelectorNavigationTests), "Shell/Home");
        return (host, (FakeSelectorNavigator)host.Root.ChildNavigator!);
    }

    [TestMethod]
    public async Task Selecting_an_item_must_show_the_default_pages_below_it()
    {
        var (host, selector) = await OpenSelector();
        using var _ = host;

        var response = await selector.SelectByUserAsync("Reports");

        Assert.IsTrue(response.Success, "Expected the item to be selected.");
        Assert.AreEqual("Shell/Reports/Costs/Chart", host.Root.ActualRoute.ToPath(), "Expected the default pages of the item, as for a route that names it.");
        Assert.AreSequenceEqual(new[] { "Shell/Home", "Shell/Reports/Costs/Chart" }, Paths(host), "Expected one entry for the selection, with the default pages.");
    }

    [TestMethod]
    public async Task Selecting_an_item_must_be_announced_once()
    {
        var (host, selector) = await OpenSelector();
        using var _ = host;
        var events = new List<string>();
        host.Status.NavigationStarted += (_, route) => events.Add("started " + route.ToPath());
        host.Status.NavigationFinished += (_, response) => events.Add("finished " + response.Route.ToPath());

        await selector.SelectByUserAsync("Reports");

        Assert.AreSequenceEqual(new[] { "started Reports", "finished Shell/Reports/Costs/Chart" }, events, "Expected one navigation, whose end has the default pages.");
    }

    [TestMethod]
    public async Task Selecting_an_item_whose_pages_are_kept_must_not_replace_them_with_the_default_ones()
    {
        var (host, selector) = await OpenSelector();
        using var _ = host;
        selector.KeptPage = "Visits";

        var response = await selector.SelectByUserAsync("Reports");

        Assert.IsTrue(response.Success, "Expected the item to be selected.");
        Assert.AreEqual("Shell/Reports/Visits", host.Root.ActualRoute.ToPath(), "Expected the page that the region inside the item still shows.");
    }

    [TestMethod]
    public async Task Selecting_an_item_whose_default_page_lacks_its_data_must_show_the_item_alone()
    {
        var (host, selector) = await OpenSelector();
        using var _ = host;

        var response = await selector.SelectByUserAsync("Orders");

        Assert.IsTrue(response.Success, "Expected the item to be selected without its default page.");
        Assert.AreEqual("Shell/Orders", host.Root.ActualRoute.ToPath(), "Expected no page without the value that it needs.");
    }

    [TestMethod]
    [DataRow("Home", true, DisplayName = "the item that is selected already")]
    [DataRow("Reports", false, DisplayName = "another item")]
    public async Task A_route_of_a_selector_must_close_a_dialog_only_when_it_selects_another_item(string item, bool isOpen)
    {
        var (host, selector) = await OpenSelector();
        using var _ = host;
        await selector.SelectByUserAsync("Home");
        await host.Root.NavigateRouteAsync(this, "!Help");
        var dialog = (FakeDialogNavigator)host.Root.LeafNavigator;

        var response = await selector.NavigateRouteAsync(this, item);

        Assert.IsTrue(response.Success, "Expected the item to be shown.");
        Assert.AreEqual(isOpen, dialog.IsOpen, "Expected the dialog to stay only over the page that stays.");
    }

    [TestMethod]
    [DataRow(false, DisplayName = "no dialog is open")]
    [DataRow(true, DisplayName = "a dialog is open")]
    public async Task A_route_of_the_selected_item_from_another_thread_must_not_read_the_selector_on_that_thread(bool hasDialog)
    {
        var (host, selector) = await OpenSelector();
        using var _ = host;
        await selector.SelectByUserAsync("Home");
        if (hasDialog) await host.Root.NavigateRouteAsync(this, "!Help");
        host.Services.GetRequiredService<ImmediateDispatcher>().HasThreadAccess = false;

        var response = await selector.NavigateRouteAsync(this, "Home");

        Assert.IsTrue(response.Success, "Expected the item to be shown.");
        Assert.AreEqual(hasDialog, host.Root.LeafNavigator is FakeDialogNavigator, "Expected the dialog over the item to stay.");
    }

    [TestMethod]
    public async Task Going_back_after_a_selection_must_show_the_item_that_was_selected_before()
    {
        var (host, selector) = await OpenSelector();
        using var _ = host;
        await selector.SelectByUserAsync("Reports");

        var response = await host.Root.GoBackAsync(this);

        Assert.IsTrue(response.Success, "Expected the move to succeed.");
        Assert.AreEqual("Home", selector.Selected, "Expected one step back to undo the selection with its default pages.");
    }

    [TestMethod]
    public async Task An_item_with_a_value_whose_region_is_empty_must_get_its_default_page_when_the_user_selects_it()
    {
        using var host = NavigationTestHost.Create(
            (views, data, routes) =>
            {
                views.Register(new ViewMap<PageView>());
                data.Register<BuildingMap>();
                routes.Register((v, d) => [
                    new NameSegment("Shell", v[typeof(PageView)], nested: [
                        new NameSegment("Home", v[typeof(PageView)]),
                        new NameSegment("Building", v[typeof(PageView)], new DataSegment("BuildingInfo", d[typeof(Building)], true, new NameSegment("Menu", v[typeof(PageView)], isDefault: true)))
                    ])
                ]);
            },
            services => services.AddSingleton(new BuildingServer()));
        host.Plan.CanClear = _ => true;
        host.Plan.ChildNavigatorType = segment => segment.Name switch { "Shell" => typeof(FakeSelectorNavigator), "Building" => typeof(FakeNavigator), _ => null };
        await host.Root.NavigateRouteAsync(this, "Shell/Building/b1/Menu");
        await host.Root.NavigateToAsync(this, host.Root.ActualRoute.Take(3));
        var selector = (FakeSelectorNavigator)host.Root.ChildNavigator!;
        await selector.SelectByUserAsync("Home");

        await selector.SelectByUserAsync("Building");

        Assert.AreEqual("Shell/Building/b1/Menu", host.Root.ActualRoute.ToPath(), "Expected the default page of the item.");
    }
}
