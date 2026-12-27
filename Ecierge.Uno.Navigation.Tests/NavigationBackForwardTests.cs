namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Tests.Doubles;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

/// <summary>
/// Going back and forward in the history of the window: the shell and the layout that are right stay, the position
/// moves only after the page was shown, and the history is not extended by the move.
/// </summary>
[TestClass, UnitTestCategory, NavigationTestCategory]
public class NavigationBackForwardTests
{
    private static string[] Names(FakeNavigator navigator) => navigator.Requests.Select(r => r.NameSegment.Name).ToArray();

    private static string[] Paths(NavigationTestHost host) => host.Root.Journal.Entries.Select(e => e.Path).ToArray();

    /// <summary>Opens the menu of building b1 and then its assets, and gives the navigator of the building pages.</summary>
    private static async Task<(NavigationTestHost Host, FakeNavigator Layout)> OpenMenuThenAssets(BuildingServer? server = null)
    {
        var host = TestRoutes.CreateHost(server ?? new BuildingServer());
        await host.Root.NavigateRouteAsync(typeof(NavigationBackForwardTests), "Building/b1/Menu");
        var layout = (FakeNavigator)host.Root.ChildNavigator!;
        await layout.NavigateRouteAsync(typeof(NavigationBackForwardTests), "Assets");
        return (host, layout);
    }

    [TestMethod]
    public async Task GoBackAsync_must_show_the_previous_page_and_keep_the_building_page()
    {
        var (host, layout) = await OpenMenuThenAssets();
        using var _ = host;

        var response = await layout.GoBackAsync(this);

        Assert.IsTrue(response.Success, "Expected the previous page to be shown.");
        Assert.AreEqual(NavigationMode.Back, response.Mode, "Expected pages to be able to tell back from a new navigation.");
        Assert.AreSequenceEqual(new[] { "Menu", "Assets", "Menu" }, Names(layout), "Expected the previous page to be created again in the region of the building.");
        Assert.ContainsSingle(host.Root.Requests, "Expected the page of the building, which is right, not to be created again.");
    }

    [TestMethod]
    public async Task GoBackAsync_from_another_thread_must_wait_for_the_view_on_the_thread_of_the_user_interface()
    {
        var (host, layout) = await OpenMenuThenAssets();
        using var _ = host;
        host.Services.GetRequiredService<ImmediateDispatcher>().HasThreadAccess = false;

        var response = await layout.GoBackAsync(this);

        Assert.IsTrue(response.Success, "Expected the previous page to be shown.");
        Assert.AreEqual("Building/b1/Menu", host.Root.ActualRoute.ToPath(), "Expected the page of the previous entry.");
    }

    [TestMethod]
    public async Task GoBackAsync_must_move_the_position_without_adding_an_entry()
    {
        var (host, layout) = await OpenMenuThenAssets();
        using var _ = host;

        await layout.GoBackAsync(this);

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu", "Building/b1/Assets" }, Paths(host), "Expected going back not to extend the history.");
        Assert.AreEqual(0, host.Root.Journal.CurrentIndex, "Expected the previous entry to be current.");
        Assert.IsTrue(host.Root.Journal.CanGoForward, "Expected the page that was left to be ahead.");
    }

    [TestMethod]
    public async Task GoBackAsync_must_announce_the_change_once_with_the_position_already_moved()
    {
        var (host, layout) = await OpenMenuThenAssets();
        using var _ = host;
        var seen = new List<(string? Path, bool CanGoForward)>();
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (s, e) =>
            seen.Add((host.Root.Journal.Current?.Path, host.Root.Journal.CanGoForward));

        await layout.GoBackAsync(this);

        var announcement = Assert.ContainsSingle(seen, "Expected one announcement for the move.");
        Assert.AreEqual("Building/b1/Menu", announcement.Path, "Expected the entry of the page that is shown to be current when the change is announced.");
        Assert.IsTrue(announcement.CanGoForward, "Expected the page that was left to be ahead when the change is announced.");
    }

    [TestMethod]
    public async Task A_failed_back_navigation_must_announce_the_failure_once_and_not_move_the_position()
    {
        var (host, layout) = await OpenMenuThenAssets();
        using var _ = host;
        host.Plan.Intercept = (_, request) => request.NameSegment.Name == "Menu" ? new NavigationResult("The page cannot be shown") : null;
        var seen = new List<(NavigationResponse? Response, int Index)>();
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (s, e) =>
            seen.Add((e.Response, host.Root.Journal.CurrentIndex));

        await layout.GoBackAsync(this);

        var announcement = Assert.ContainsSingle(seen, "Expected one announcement for the failed move.");
        Assert.IsFalse(announcement.Response!.Success, "Expected the listeners to learn that the page was not shown.");
        Assert.AreEqual(1, announcement.Index, "Expected the position to stay where it was.");
    }

    [TestMethod]
    public async Task GoForwardAsync_must_return_to_the_page_that_back_left()
    {
        var (host, layout) = await OpenMenuThenAssets();
        using var _ = host;
        await layout.GoBackAsync(this);

        var response = await layout.GoForwardAsync(this);

        Assert.IsTrue(response.Success, "Expected the page to be shown again.");
        Assert.AreEqual(NavigationMode.Forward, response.Mode, "Expected forward to be told apart.");
        Assert.AreEqual("Assets", Names(layout)[^1], "Expected the page that was left.");
        Assert.AreEqual(1, host.Root.Journal.CurrentIndex, "Expected the position to return.");
    }

    [TestMethod]
    public async Task GoBackAsync_without_an_earlier_entry_must_fail_and_change_nothing()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Login");

        var response = await host.Root.GoBackAsync(this);

        Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected a failure when there is no page to go back to.");
        Assert.AreSequenceEqual(new[] { "Login" }, Paths(host), "Expected the history not to change.");
        Assert.ContainsSingle(host.Root.Requests, "Expected no navigation.");
    }

    [TestMethod]
    public async Task GoForwardAsync_at_the_last_entry_must_fail()
    {
        var (host, layout) = await OpenMenuThenAssets();
        using var _ = host;

        var response = await layout.GoForwardAsync(this);

        Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected a failure when nothing is ahead.");
        Assert.AreEqual(1, host.Root.Journal.CurrentIndex, "Expected the position not to change.");
    }

    [TestMethod]
    public async Task A_new_navigation_after_going_back_must_drop_the_forward_history()
    {
        var (host, layout) = await OpenMenuThenAssets();
        using var _ = host;
        await layout.GoBackAsync(this);

        await layout.NavigateRouteAsync(this, "Details/Floors");

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu", "Building/b1/Details/Floors" }, Paths(host), "Expected the page that was left to be gone from the history.");
        Assert.IsFalse(host.Root.Journal.CanGoForward, "Expected nothing ahead.");
    }

    [TestMethod]
    public async Task GoAsync_must_move_over_several_entries()
    {
        var (host, layout) = await OpenMenuThenAssets();
        using var _ = host;
        await layout.NavigateRouteAsync(this, "Details/Floors");

        var response = await layout.GoAsync(this, -2);

        Assert.IsTrue(response.Success, "Expected the first page to be shown.");
        Assert.AreEqual(0, host.Root.Journal.CurrentIndex, "Expected the position to move by two.");
        Assert.AreEqual("Menu", Names(layout)[^1], "Expected the page of the entry that was reached.");
    }

    [TestMethod]
    public async Task A_failed_back_navigation_must_leave_the_position_and_offer_a_retry()
    {
        var (host, layout) = await OpenMenuThenAssets();
        using var _ = host;
        var fail = true;
        host.Plan.Intercept = (_, request) => fail && request.NameSegment.Name == "Menu" ? new NavigationResult("The page cannot be shown") : null;

        var response = await layout.GoBackAsync(this);

        var failed = response as NavigationFailedResponse;
        Assert.IsNotNull(failed, "Expected the failure of the page to be reported.");
        Assert.AreEqual(1, host.Root.Journal.CurrentIndex, "Expected the position to stay, as the previous page was not shown.");
        Assert.IsNotNull(failed.Retry, "Expected going back to be repeatable.");

        fail = false;
        var retried = await failed.Retry();

        Assert.IsTrue(retried.Success, "Expected the retry to show the page.");
        Assert.AreEqual(0, host.Root.Journal.CurrentIndex, "Expected the position to move once the page was shown.");
    }

    [TestMethod]
    public async Task Going_back_to_another_building_must_not_load_the_buildings_again()
    {
        var server = new BuildingServer();
        using var host = TestRoutes.CreateHost(server);
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        await host.Root.NavigateRouteAsync(this, "Building/b2/Menu");

        var back = await host.Root.GoBackAsync(this);
        var forward = await host.Root.GoForwardAsync(this);

        Assert.IsTrue(back.Success && forward.Success, "Expected both moves to succeed.");
        Assert.AreSequenceEqual(new[] { "b1", "b2" }, server.Requests, "Expected the entries of the history to hold the handles of the buildings, which are loaded, instead of ids to load.");
        Assert.AreEqual("Building/b2/Menu", host.Root.Journal.Current!.Path, "Expected the last building to be current again.");
    }

    [TestMethod]
    public async Task The_route_text_minus_must_go_back()
    {
        var (host, layout) = await OpenMenuThenAssets();
        using var _ = host;

        var response = await layout.NavigateRouteAsync(this, "-");

        Assert.IsTrue(response.Success, "Expected the previous page to be shown.");
        Assert.AreEqual(NavigationMode.Back, response.Mode, "Expected the text to be the same as going back.");
        Assert.AreEqual(0, host.Root.Journal.CurrentIndex, "Expected the position to move.");
    }

    [TestMethod]
    public async Task The_route_text_minus_slash_must_leave_the_page_as_the_only_entry_of_the_history()
    {
        var (host, layout) = await OpenMenuThenAssets();
        using var _ = host;

        await host.Root.NavigateRouteAsync(this, "-/Login");

        Assert.AreSequenceEqual(new[] { "Login" }, Paths(host), "Expected nothing to lead back to the pages before the login.");
        Assert.IsFalse(host.Root.Journal.CanGoBack, "Expected Back to be unavailable.");
        Assert.AreEqual("Login", host.Root.Requests[^1].NameSegment.Name, "Expected the page to be shown.");
    }

    [TestMethod]
    public async Task The_route_text_minus_slash_must_keep_the_history_when_the_route_cannot_be_read()
    {
        var (host, layout) = await OpenMenuThenAssets();
        using var _ = host;
        var before = Paths(host);

        await Assert.ThrowsAsync<Routing.InvalidRouteException>(
            async () => await host.Root.NavigateRouteAsync(this, "-/Nowhere"),
            "Expected a segment that does not exist to be refused.");

        Assert.AreSequenceEqual(before, Paths(host), "Expected the way back to stay, as no page took the place of the pages.");
        Assert.AreEqual(1, host.Root.Journal.CurrentIndex, "Expected the position not to change.");
    }

    [TestMethod]
    public async Task The_route_text_minus_slash_must_keep_the_history_when_the_rules_refuse_the_page()
    {
        using var host = TestRoutes.CreateHost(
            new BuildingServer(),
            services =>
            {
                services.RemoveAll<IAuthorizationService>();
                services.AddSingleton<IAuthorizationService>(new PredicateAuthorizationService(route => route.ToPath() != "Login"));
            });
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var before = Paths(host);

        var response = await host.Root.NavigateRouteAsync(this, "-/Login");

        Assert.IsInstanceOfType<NavigationDeniedResponse>(response, "Expected the rules to refuse the page.");
        Assert.AreSequenceEqual(before, Paths(host), "Expected the user not to lose the way back for a page that was refused.");
    }

    [TestMethod]
    public async Task The_route_text_minus_slash_must_keep_the_history_when_the_navigation_fails()
    {
        var server = new BuildingServer();
        using var host = TestRoutes.CreateHost(server);
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var before = Paths(host);
        server.IsDown = true;

        var response = await host.Root.NavigateRouteAsync(this, "-/Building/b2/Menu");

        Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the load of the building to fail.");
        Assert.AreSequenceEqual([.. before, "Building/b2"], Paths(host), "Expected the way back to stay, and the page of the building, which is shown, to have an entry.");
    }

    [TestMethod]
    [DataRow(false, DisplayName = "fails")]
    [DataRow(true, DisplayName = "throws")]
    public async Task Going_back_to_a_page_that_opens_only_partly_must_move_the_position_to_its_entry(bool isThrown)
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        await host.Root.NavigateRouteAsync(this, "Login");
        host.Plan.Intercept = (_, request) => request.NameSegment.Name != "Menu" ? null
            : isThrown ? throw new InvalidOperationException("The page cannot be created")
            : new NavigationResult("The page cannot be shown");

        var back = host.Root.GoBackAsync(this).AsTask();
        if (isThrown) await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => back, "Expected the failure to reach the caller.");
        else Assert.IsInstanceOfType<NavigationFailedResponse>(await back, "Expected the move to fail.");

        Assert.AreEqual("Building/b1", host.Root.ActualRoute.ToPath(), "Expected the page of the building to be shown.");
        Assert.AreEqual(0, host.Root.Journal.CurrentIndex, "Expected the position at the entry whose first page is shown.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Menu", "Login" }, Paths(host), "Expected the way forward to stay.");
    }

    [TestMethod]
    public async Task The_entry_of_a_page_that_the_history_dropped_while_it_opened_partly_must_be_recorded_again()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        await host.Root.NavigateRouteAsync(this, "Login");
        host.Plan.Intercept = (_, request) =>
        {
            if (request.NameSegment.Name != "Menu") return null;
            host.Root.Journal.Clear();
            return new NavigationResult("The page cannot be shown");
        };

        await host.Root.GoBackAsync(this);

        Assert.AreSequenceEqual(new[] { "Building/b1" }, Paths(host), "Expected the page that is shown to have an entry.");
    }

    [TestMethod]
    [DataRow(-1)]
    [DataRow(0)]
    public async Task Going_by_less_than_one_entry_must_be_refused(int steps)
    {
        var (host, layout) = await OpenMenuThenAssets();
        using var _ = host;

        await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(async () => await layout.GoBackAsync(this, steps), "Expected going back not to go forward.");
        await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(async () => await layout.GoForwardAsync(this, steps), "Expected going forward not to go back.");

        Assert.AreEqual(1, host.Root.Journal.CurrentIndex, "Expected the position to stay.");
    }

    [TestMethod]
    public async Task The_route_text_slash_must_start_at_the_root_whatever_the_navigator()
    {
        var (host, layout) = await OpenMenuThenAssets();
        using var _ = host;

        await layout.NavigateRouteAsync(this, "/Login");

        Assert.AreEqual("Login", host.Root.Requests[^1].NameSegment.Name, "Expected the root navigator to show the page.");
        Assert.AreEqual("Login", host.Root.Journal.Current!.Path, "Expected the whole route to be the location.");
    }

    [TestMethod]
    public async Task The_route_text_dot_dot_slash_must_start_at_the_parent_region()
    {
        var (host, layout) = await OpenMenuThenAssets();
        using var _ = host;

        await layout.NavigateRouteAsync(this, "../Login");

        Assert.AreEqual("Login", host.Root.Requests[^1].NameSegment.Name, "Expected the region above to show the page.");
    }

    [TestMethod]
    public async Task A_route_text_that_goes_above_the_root_must_throw()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            async () => await host.Root.NavigateRouteAsync(this, "../Login"),
            "Expected a route that starts above the first region to be refused.");
    }

    [TestMethod]
    [DataRow(-1, DisplayName = "back")]
    [DataRow(1, DisplayName = "forward")]
    public async Task Going_to_a_dialog_that_has_no_view_must_throw_and_leave_the_position(int delta)
    {
        using var host = NavigationTestHost.Create((views, _, routes) =>
        {
            views.Register(new ViewMap<PageView>());
            routes.Register((v, _) => [new NameSegment(TestRoutes.Login, v[typeof(PageView)]), new DialogSegment("Broken")]);
        });
        var journal = host.Root.Journal;
        journal.Record(host.Root.ParseRoute("!Broken"), HistoryMode.Push);
        await host.Root.NavigateRouteAsync(this, TestRoutes.Login);
        journal.Record(host.Root.ParseRoute("!Broken"), HistoryMode.Push);
        journal.MoveTo(1);

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            async () => await host.Root.GoAsync(this, delta),
            "Expected the mistake in the registration not to be hidden behind a failed response.");

        Assert.AreEqual(1, journal.CurrentIndex, "Expected the history to stay at the page that is shown.");
    }

    [TestMethod]
    public async Task Going_back_to_a_page_that_had_nothing_below_it_must_empty_the_region_below()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var layout = (FakeNavigator)host.Root.ChildNavigator!;
        host.Root.Journal.Record(host.Root.Journal.Current!.Route.Take(2), HistoryMode.Replace);
        await layout.NavigateRouteAsync(this, "Assets");

        var response = await layout.GoBackAsync(this);

        Assert.IsTrue(response.Success, "Expected going back to succeed once the region was emptied.");
        Assert.AreEqual(1, layout.ClearCount, "Expected the region of the building pages to be emptied.");
        Assert.AreEqual("Building/b1", host.Root.ActualRoute.ToPath(), "Expected the route of what is shown.");
        Assert.AreEqual(0, host.Root.Journal.CurrentIndex, "Expected the position to move.");
    }

    [TestMethod]
    public async Task Going_back_must_fail_when_the_region_below_cannot_be_emptied()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var layout = (FakeNavigator)host.Root.ChildNavigator!;
        host.Root.Journal.Record(host.Root.Journal.Current!.Route.Take(2), HistoryMode.Replace);
        await layout.NavigateRouteAsync(this, "Assets");

        var response = await layout.GoBackAsync(this);

        Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected a page that cannot be removed to fail the move.");
        Assert.AreEqual(1, host.Root.Journal.CurrentIndex, "Expected the position to stay with the page that is shown.");
    }

    [TestMethod]
    public async Task Emptying_a_region_must_ask_the_rules_about_the_route_that_it_leaves()
    {
        var allowed = true;
        using var host = TestRoutes.CreateHost(
            new BuildingServer(),
            services =>
            {
                services.RemoveAll<IAuthorizationService>();
                services.AddSingleton<IAuthorizationService>(new PredicateAuthorizationService(route => allowed || route.ToPath() != "Building/b1"));
            });
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var layout = (FakeNavigator)host.Root.ChildNavigator!;
        var target = host.Root.ActualRoute.Take(2);
        allowed = false;

        var response = await host.Root.NavigateToAsync(this, target);

        Assert.IsInstanceOfType<NavigationDeniedResponse>(response, "Expected the rules to refuse the route that emptying the region would show.");
        Assert.AreEqual(0, layout.ClearCount, "Expected the page to stay.");
        Assert.AreEqual("Building/b1/Menu", host.Root.ActualRoute.ToPath(), "Expected the route that is shown not to change.");
    }

    /// <summary>
    /// Opens the menu of building b1 and then its assets, with rules that refuse the route from the time that the
    /// returned action is called. They allow the names of its pages in any other route.
    /// </summary>
    private static async Task<(NavigationTestHost Host, FakeNavigator Layout, Action Refuse)> OpenMenuThenAssetsWithRules(string refused)
    {
        var isRefused = false;
        var host = TestRoutes.CreateHost(
            new BuildingServer(),
            services => services
                .RemoveAll<IAuthorizationService>()
                .AddSingleton<IAuthorizationService>(new PredicateAuthorizationService(route => !isRefused || route.ToPath() != refused))
        );
        await host.Root.NavigateRouteAsync(typeof(NavigationBackForwardTests), "Building/b1/Menu");
        var layout = (FakeNavigator)host.Root.ChildNavigator!;
        await layout.NavigateRouteAsync(typeof(NavigationBackForwardTests), "Assets");
        return (host, layout, () => isRefused = true);
    }

    [TestMethod]
    public async Task A_route_that_changes_only_the_last_page_must_ask_the_rules_about_the_whole_route()
    {
        var (host, layout, refuse) = await OpenMenuThenAssetsWithRules("Building/b1/Menu");
        using var _ = host;
        refuse();

        // The page of the building stays, and the navigator of the pages below it is asked to show only the menu
        var response = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Building/b1/Menu"));

        var denied = Assert.IsInstanceOfType<NavigationDeniedResponse>(response, "Expected the rules to refuse the whole route.");
        Assert.AreEqual("Building/b1/Menu", denied.RequestedRoute!.ToPath(), "Expected the refused route to be kept for the retry.");
        Assert.AreSequenceEqual(new[] { "Menu", "Assets" }, Names(layout), "Expected the page of the refused route not to be created.");
        Assert.AreEqual("Building/b1/Assets", host.Root.ActualRoute.ToPath(), "Expected the route that is shown not to change.");
    }

    [TestMethod]
    public async Task Going_back_to_a_route_that_the_rules_refuse_by_now_must_keep_the_page_and_the_position()
    {
        var (host, layout, refuse) = await OpenMenuThenAssetsWithRules("Building/b1/Menu");
        using var _ = host;
        refuse();

        var response = await layout.GoBackAsync(this);

        Assert.IsInstanceOfType<NavigationDeniedResponse>(response, "Expected the rules to be asked about the route of the entry.");
        Assert.AreEqual("Building/b1/Assets", host.Root.ActualRoute.ToPath(), "Expected the route that is shown not to change.");
        Assert.AreEqual(1, host.Root.Journal.CurrentIndex, "Expected the position to stay with the page that is shown.");
    }

    [TestMethod]
    public async Task A_route_without_segments_must_not_empty_the_window()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, "Login");

        var response = await host.Root.NavigateToAsync(this, Routing.Route.Empty, HistoryMode.Reset);

        Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected a route that names no page to be refused.");
        Assert.AreEqual(0, host.Root.ClearCount, "Expected the page to stay.");
        Assert.AreSequenceEqual(new[] { "Login" }, Paths(host), "Expected the history to hold the page that is shown.");
    }

    [TestMethod]
    public async Task A_move_to_an_entry_that_was_dropped_meanwhile_must_record_the_page_that_is_shown()
    {
        var (host, layout) = await OpenMenuThenAssets();
        using var _ = host;
        host.Plan.Intercept = (_, request) =>
        {
            if (request.NameSegment.Name == "Menu") host.Root.Journal.Clear();
            return null;
        };

        var response = await layout.GoBackAsync(this);

        Assert.IsTrue(response.Success, "Expected the page to be shown.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Menu" }, Paths(host), "Expected the history to hold the page that is shown, as its entry was dropped meanwhile.");
    }

    /// <summary>
    /// Opens Shell/Home/Details, where a selector picks Home and the region inside it shows Details.
    /// </summary>
    private static async Task<(NavigationTestHost Host, FakeSelectorNavigator Selector, FakeNavigator Content)> OpenPageInsideSelector()
    {
        var host = NavigationTestHost.Create((views, _, routes) =>
        {
            views.Register(new ViewMap<PageView>());
            routes.Register((v, _) => [
                new NameSegment("Shell", v[typeof(PageView)], nested: [new NameSegment("Home", nested: [new NameSegment("Details", v[typeof(PageView)])])])
            ]);
        });
        host.Plan.ChildNavigatorType = segment => segment.Name switch
        {
            "Shell" => typeof(FakeSelectorNavigator),
            "Home" => typeof(FakeNavigator),
            _ => null
        };
        await host.Root.NavigateRouteAsync(typeof(NavigationBackForwardTests), "Shell/Home/Details");
        var selector = (FakeSelectorNavigator)host.Root.ChildNavigator!;
        return (host, selector, (FakeNavigator)selector.ChildNavigator!);
    }

    [TestMethod]
    public async Task Emptying_a_selector_must_empty_the_region_inside_it()
    {
        var (host, selector, content) = await OpenPageInsideSelector();
        using var _ = host;
        host.Plan.CanClear = _ => true;

        var response = await host.Root.NavigateToAsync(this, host.Root.ActualRoute.Take(1));

        Assert.IsTrue(response.Success, "Expected the selector to be emptied.");
        Assert.AreEqual(1, content.ClearCount, "Expected the page inside the selector not to stay on the screen.");
        Assert.AreEqual(string.Empty, selector.Selected, "Expected nothing to be selected.");
    }

    [TestMethod]
    public async Task A_selector_whose_content_cannot_be_emptied_must_keep_its_selection()
    {
        var (host, selector, _) = await OpenPageInsideSelector();
        using var _ = host;

        var response = await host.Root.NavigateToAsync(this, host.Root.ActualRoute.Take(1));

        Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the move to fail while the page cannot be removed.");
        Assert.AreEqual("Home", selector.Selected, "Expected the selection to stay with the page that stays.");
    }

    [TestMethod]
    public async Task A_retry_of_a_failed_move_must_go_to_the_entry_that_failed()
    {
        var (host, layout) = await OpenMenuThenAssets();
        using var _ = host;
        var fail = true;
        host.Plan.Intercept = (_, request) => fail && request.NameSegment.Name == "Menu" ? new NavigationResult("The page cannot be shown") : null;
        var failed = (NavigationFailedResponse)await layout.GoBackAsync(this);
        fail = false;
        await layout.NavigateRouteAsync(this, "MyProperty");

        var retried = await failed.Retry!();

        Assert.IsTrue(retried.Success, "Expected the retry to show the page.");
        Assert.AreEqual("Building/b1/Menu", host.Root.Journal.Current!.Path, "Expected the entry that failed, not the one that is now before the current one.");
    }

    [TestMethod]
    public async Task The_route_text_minus_slash_alone_must_keep_only_the_page_that_is_shown()
    {
        var (host, _) = await OpenMenuThenAssets();
        using var _ = host;

        var response = await host.Root.NavigateRouteAsync(this, "-/");

        Assert.IsTrue(response.Success, "Expected clearing the history to succeed.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Assets" }, Paths(host), "Expected the page that is shown to be the only entry.");
    }

    [TestMethod]
    public async Task A_page_that_goes_back_while_it_is_created_must_not_take_the_place_of_the_page_of_the_move()
    {
        using var host = NavigationTestHost.Create((views, _, routes) =>
        {
            views.Register(new ViewMap<PageView>());
            routes.Register((v, _) => [
                new NameSegment("First", v[typeof(PageView)]),
                new NameSegment("Second", v[typeof(PageView)]),
                new NameSegment("Third", v[typeof(PageView)])
            ]);
        });
        await host.Root.NavigateRouteAsync(this, "First");
        await host.Root.NavigateRouteAsync(this, "Second");
        Task<NavigationResponse>? back = null;
        // As a view model that goes back from its constructor, before the control gets the view of the page
        host.Plan.Intercept = (_, request) =>
        {
            if (request.NameSegment.Name == "Third") back ??= host.Root.GoBackAsync(this).AsTask();
            return null;
        };

        await host.Root.NavigateRouteAsync(this, "Third");
        await back!;

        Assert.AreEqual("First", host.Root.ActualRoute.ToPath(), "Expected the page of the move.");
        Assert.AreEqual("First", host.Root.NavigatedName, "Expected the control to show the page of the route.");
    }
}
