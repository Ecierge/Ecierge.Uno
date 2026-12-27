namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Tests.Doubles;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

/// <summary>
/// What the navigators do to the history of the window: one entry per navigation of a route, however many regions
/// took part in it, and none for a navigation that failed or that is not kept.
/// </summary>
[TestClass, UnitTestCategory, NavigationTestCategory]
public class NavigationHistoryTests
{
    private static NavigationTestHost CreateHost(BuildingServer? server = null)
     => TestRoutes.CreateHost(server ?? new BuildingServer());

    private static string[] Paths(NavigationTestHost host) => host.Root.Journal.Entries.Select(e => e.Path).ToArray();

    [TestMethod]
    public async Task A_route_through_several_regions_must_add_one_entry_with_the_whole_route()
    {
        using var host = CreateHost();

        await host.Root.NavigateRouteAsync(this, "Building/b1/Details/Floors");

        Assert.AreSequenceEqual(new[] { "Building/b1/Details/Floors" }, Paths(host), "Expected one entry from the root to the last page.");
    }

    [TestMethod]
    public async Task A_route_must_be_recorded_with_the_default_segments_it_was_completed_with()
    {
        using var host = CreateHost();

        await host.Root.NavigateRouteAsync(this, "Building/b1");

        Assert.AreSequenceEqual(new[] { "Building/b1/MyProperty" }, Paths(host), "Expected the default page to be part of the location.");
    }

    [TestMethod]
    public async Task Navigations_must_be_recorded_in_the_order_they_were_made()
    {
        using var host = CreateHost();

        await host.Root.NavigateRouteAsync(this, "Login");
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        await ((FakeNavigator)host.Root.ChildNavigator!).NavigateRouteAsync(this, "Assets");

        Assert.AreSequenceEqual(new[] { "Login", "Building/b1/Menu", "Building/b1/Assets" }, Paths(host), "Expected a page of a nested region to be recorded as the whole route.");
        Assert.AreEqual(2, host.Root.Journal.CurrentIndex, "Expected the last page to be current.");
    }

    [TestMethod]
    public async Task Navigating_to_the_page_that_is_shown_must_not_add_an_entry()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Login");

        await host.Root.NavigateRouteAsync(this, "Login");

        Assert.AreSequenceEqual(new[] { "Login" }, Paths(host), "Expected the same location not to be a new step of the history.");
    }

    [TestMethod]
    public async Task A_redirect_with_Replace_must_not_leave_the_page_it_replaced()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Login");

        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu", null, HistoryMode.Replace);

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu" }, Paths(host), "Expected Back not to lead to the login page.");
    }

    [TestMethod]
    public async Task A_redirect_after_a_failed_reset_must_not_clear_the_history()
    {
        var slow = new TaskCompletionSource<Building>();
        var server = new BuildingServer
        {
            Answer = id => id switch
            {
                "b2" => slow.Task,
                "b3" => Task.FromException<Building>(new HttpRequestException("The server is down")),
                _ => Task.FromResult(new Building(id, "Hall"))
            }
        };
        using var host = CreateHost(server);
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        Task<NavigationResponse>? redirect = null;
        host.Status.NavigationFailed += (_, _) => redirect ??= host.Root.NavigateRouteAsync(this, "Building/b2/Menu").AsTask();

        var failed = await host.Root.NavigateRouteAsync(this, "-/Building/b3/Menu");
        slow.SetResult(new Building("b2", "Hall"));
        var redirected = await redirect!;

        Assert.IsFalse(failed.Success, "Expected the page of the reset not to open.");
        Assert.IsTrue(redirected.Success, "Expected the redirect to open its page.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Menu", "Building/b3", "Building/b2/Menu" }, Paths(host), "Expected a reset that failed not to clear the history.");
    }

    [TestMethod]
    public async Task A_bare_clear_qualifier_must_keep_the_page_that_is_shown_as_the_only_entry()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        await host.Root.NavigateRouteAsync(this, "Building/b1/Assets");
        // The region inside the building has a default page, which is not the one that is shown
        var layout = (FakeNavigator)host.Root.ChildNavigator!;

        var response = await layout.NavigateRouteAsync(this, "-/");

        Assert.IsTrue(response.Success, "Expected the history to be cleared.");
        Assert.AreEqual("Assets", layout.NavigatedName, "Expected the page that is shown to stay.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Assets" }, Paths(host), "Expected the page that is shown as the only entry.");
    }

    [TestMethod]
    public async Task A_bare_clear_qualifier_must_not_need_the_data_of_the_default_page()
    {
        using var host = NavigationTestHost.Create(
            (views, data, routes) =>
            {
                views.Register(new ViewMap<PageView>());
                data.Register<BuildingMap>();
                routes.Register((v, d) => [
                    new NameSegment("Login", v[typeof(PageView)]),
                    new NameSegment("Building", v[typeof(PageView)], new DataSegment("BuildingInfo", d[typeof(Building)])) { IsDefault = true }
                ]);
            },
            services => services.AddSingleton(new BuildingServer()));
        await host.Root.NavigateRouteAsync(this, "Login");

        var response = await host.Root.NavigateRouteAsync(this, "-/");

        Assert.IsTrue(response.Success, "Expected the history to be cleared without the default page of the region.");
        Assert.AreSequenceEqual(new[] { "Login" }, Paths(host), "Expected the page that is shown as the only entry.");
    }

    [TestMethod]
    public async Task A_navigation_with_Skip_must_not_be_recorded()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Login");

        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu", null, HistoryMode.Skip);

        Assert.AreSequenceEqual(new[] { "Login" }, Paths(host), "Expected the history not to know about a page that is not kept.");
    }

    [TestMethod]
    public async Task A_navigation_that_fails_before_it_shows_a_page_must_not_be_recorded()
    {
        using var host = CreateHost();
        host.Plan.Intercept = (_, request) => request.NameSegment.Name == TestRoutes.Building ? new NavigationResult("No building") : null;
        await host.Root.NavigateRouteAsync(this, "Login");

        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");

        Assert.AreEqual("Login", host.Root.ActualRoute.ToPath(), "Expected the page before to stay.");
        Assert.AreSequenceEqual(new[] { "Login" }, Paths(host), "Expected the history to hold only what was shown.");
    }

    [TestMethod]
    [DataRow(HistoryMode.Push, "Login,Building/b1", DisplayName = "adds an entry")]
    [DataRow(HistoryMode.Replace, "Building/b1", DisplayName = "replaces the current entry")]
    [DataRow(HistoryMode.Skip, "Login", DisplayName = "records nothing")]
    [DataRow(HistoryMode.Reset, "Login,Building/b1", DisplayName = "does not lose the way back")]
    public async Task A_navigation_that_shows_only_its_first_page_must_be_recorded_with_that_page(HistoryMode historyMode, string expected)
    {
        using var host = CreateHost(new BuildingServer { IsDown = true });
        await host.Root.NavigateRouteAsync(this, "Login");

        var response = await host.Root.NavigateRouteAsync(this, "Building/b1/Menu", null, historyMode);

        Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the page below the building to need the building.");
        Assert.AreEqual("Building/b1", host.Root.ActualRoute.ToPath(), "Expected the page of the building to be shown.");
        Assert.AreSequenceEqual(expected.Split(','), Paths(host), "Expected the history to follow what is on the screen.");
    }

    [TestMethod]
    public async Task A_navigation_whose_second_page_throws_must_be_recorded_with_the_first_one()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        host.Plan.Intercept = (_, request) => request.NameSegment.Name == "Floors" ? throw new InvalidOperationException("The page cannot be created") : null;

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            async () => await host.Root.ChildNavigator!.NavigateRouteAsync(this, "Details/Floors"),
            "Expected the failure to reach the caller.");

        Assert.AreEqual("Building/b1/Details", host.Root.ActualRoute.ToPath(), "Expected the first page to be shown.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Menu", "Building/b1/Details" }, Paths(host), "Expected the page that is shown to have an entry.");
    }

    [TestMethod]
    public async Task A_navigation_whose_second_page_is_refused_must_be_recorded_with_the_first_one()
    {
        // Every step asks the rules about the route again, so the answer can change between the pages
        var questions = 0;
        using var host = TestRoutes.CreateHost(
            new BuildingServer(),
            services =>
            {
                services.RemoveAll<IAuthorizationService>();
                services.AddSingleton<IAuthorizationService>(new PredicateAuthorizationService(route => route.LastNamedSegment?.Segment.Name != "Floors" || questions++ == 0));
            });
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");

        var response = await host.Root.ChildNavigator!.NavigateRouteAsync(this, "Details/Floors");

        Assert.IsInstanceOfType<NavigationDeniedResponse>(response, "Expected the rules to refuse the second page.");
        Assert.AreEqual("Building/b1/Details", host.Root.ActualRoute.ToPath(), "Expected the first page to be shown.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Menu", "Building/b1/Details" }, Paths(host), "Expected the page that is shown to have an entry.");
    }

    [TestMethod]
    [DataRow(false, "Login,Building/b1/Menu", DisplayName = "at once")]
    [DataRow(true, "Login,Building/b1,MyLogin,Building/b1/Menu", DisplayName = "after the user went on")]
    public async Task A_retry_must_take_the_place_of_the_entry_of_the_part_that_was_shown(bool isLater, string expected)
    {
        var server = new BuildingServer { IsDown = true };
        using var host = CreateHost(server);
        await host.Root.NavigateRouteAsync(this, "Login");
        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(await host.Root.NavigateRouteAsync(this, "Building/b1/Menu"), "Expected the building not to load.");
        if (isLater) await host.Root.NavigateRouteAsync(this, "Login");
        server.IsDown = false;

        var response = await failed.Retry!();

        Assert.IsTrue(response.Success, "Expected the retry to show the page.");
        Assert.AreSequenceEqual(expected.Replace("MyLogin", "Login", StringComparison.Ordinal).Split(','), Paths(host), "Expected one entry for the page, wherever the user is.");
    }

    [TestMethod]
    public async Task A_denied_navigation_must_not_be_recorded()
    {
        using var host = TestRoutes.CreateHost(
            new BuildingServer(),
            services =>
            {
                services.RemoveAll<IAuthorizationService>();
                services.AddSingleton<IAuthorizationService>(new PredicateAuthorizationService(route => route.ToPath() != "Building/b1/Menu"));
            });
        await host.Root.NavigateRouteAsync(this, "Login");

        var response = await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");

        Assert.IsInstanceOfType<NavigationDeniedResponse>(response, "Expected the rules to refuse the page.");
        Assert.AreSequenceEqual(new[] { "Login" }, Paths(host), "Expected a page that was refused not to be in the history.");
    }

    [TestMethod]
    public async Task RouteChanged_must_be_raised_once_per_navigation_after_the_history_was_updated()
    {
        using var host = CreateHost();
        var seen = new List<string?>();
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (_, _) => seen.Add(host.Root.Journal.Current?.Path);

        await host.Root.NavigateRouteAsync(this, "Building/b1/Details/Floors");

        Assert.AreSequenceEqual(new[] { "Building/b1/Details/Floors" }, seen, "Expected one announcement for the whole route, with the entry already in the history.");
    }

    [TestMethod]
    public async Task NavigateToAsync_must_not_announce_a_route_that_is_shown_already()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var announced = 0;
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (_, _) => announced++;

        var response = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Building/b1/Menu"));

        Assert.IsTrue(response.Success, "Expected the route to count as shown.");
        Assert.AreEqual(0, announced, "Expected nothing to be announced, as nothing changed.");
    }

    [TestMethod]
    public async Task RouteChanged_must_also_be_raised_when_the_navigation_failed()
    {
        using var host = CreateHost(new BuildingServer { IsDown = true });
        var responses = new List<NavigationResponse?>();
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (_, args) => responses.Add(args.Response);

        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");

        Assert.IsFalse(Assert.ContainsSingle(responses)!.Success, "Expected listeners to learn that the route did not change as asked.");
    }

    [TestMethod]
    public async Task Overlapping_navigations_must_be_recorded_once_and_announced_once_with_the_mode_of_the_outermost()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Login", null, HistoryMode.Skip);
        var announced = 0;
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (_, _) => announced++;
        var updater = host.Services.GetRequiredService<IRouteUpdater>();
        var response = new NavigationSuccessfulResponse(host.Root.ActualRoute, host.Root);

        var outer = updater.StartNavigation(host.Root, HistoryMode.Push, NavigationMode.New);
        var inner = updater.StartNavigation(host.Root, HistoryMode.Skip, NavigationMode.New);
        await inner.CompleteAsync(response);
        Assert.IsEmpty(host.Root.Journal.Entries, "Expected nothing to be recorded while the outer navigation runs.");
        Assert.AreEqual(0, announced, "Expected nothing to be announced while the outer navigation runs.");
        await outer.CompleteAsync(response);

        Assert.AreSequenceEqual(new[] { "Login" }, Paths(host), "Expected the outermost navigation to decide what is recorded.");
        Assert.AreEqual(1, announced, "Expected one announcement for both navigations.");
    }

    [TestMethod]
    public async Task Navigations_started_from_several_threads_must_leave_no_navigation_open()
    {
        using var host = CreateHost();
        var updater = host.Services.GetRequiredService<IRouteUpdater>();
        await host.Root.NavigateRouteAsync(this, "Login", null, HistoryMode.Skip);
        var response = new NavigationSuccessfulResponse(host.Root.ActualRoute, host.Root);

        await Parallel.ForAsync(0, 100, async (_, _) =>
        {
            var navigation = updater.StartNavigation(host.Root, HistoryMode.Push, NavigationMode.New);
            await Task.Yield();
            await navigation.CompleteAsync(response);
        });
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");

        Assert.AreSequenceEqual(new[] { "Login", "Building/b1/Menu" }, Paths(host), "Expected the count of open navigations to return to zero, so that the next one is recorded.");
    }

    [TestMethod]
    public async Task A_listener_of_the_start_must_get_the_route_before_its_pages_are_created()
    {
        using var host = CreateHost();
        var started = new List<(string Path, int PageCount)>();
        host.Root.NavigationStatus.NavigationStarted += (_, route) => started.Add((route.ToPath(), host.Plan.Navigated.Count));

        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");

        Assert.AreSequenceEqual(new[] { ("Building/b1/Menu", 0) }, started, "Expected the whole route once, before the first page.");
    }

    [TestMethod]
    [DataRow(false, DisplayName = "on the thread of the user interface")]
    [DataRow(true, DisplayName = "off the thread of the user interface")]
    public async Task A_listener_of_the_start_that_fails_must_not_leave_the_navigation_open(bool isCalledFromAnotherThread)
    {
        using var host = CreateHost();
        host.Services.GetRequiredService<ImmediateDispatcher>().HasThreadAccess = !isCalledFromAnotherThread;
        EventHandler<Routing.Route> failing = (_, _) => throw new InvalidOperationException("The listener failed.");
        host.Root.NavigationStatus.NavigationStarted += failing;

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            async () => await host.Root.NavigateRouteAsync(this, "Login"),
            "Expected the failure of the listener to reach the caller.");
        host.Root.NavigationStatus.NavigationStarted -= failing;
        var announced = 0;
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (_, _) => announced++;
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu" }, Paths(host), "Expected the next navigation to be recorded: the one that failed was closed, so it does not hold the next one back.");
        Assert.AreEqual(1, announced, "Expected the next navigation to be announced.");
    }

    [TestMethod]
    [DataRow(false, DisplayName = "on the thread of the user interface")]
    [DataRow(true, DisplayName = "off the thread of the user interface")]
    public async Task A_listener_of_the_end_that_fails_must_not_leave_the_navigation_open(bool isCalledFromAnotherThread)
    {
        using var host = CreateHost();
        host.Services.GetRequiredService<ImmediateDispatcher>().HasThreadAccess = !isCalledFromAnotherThread;
        EventHandler<NavigationResponse> failing = (_, _) => throw new InvalidOperationException("The listener failed.");
        host.Root.NavigationStatus.NavigationFinished += failing;

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            async () => await host.Root.NavigateRouteAsync(this, "Login"),
            "Expected the failure of the listener to reach the caller.");
        host.Root.NavigationStatus.NavigationFinished -= failing;
        var announced = 0;
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (_, _) => announced++;
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");

        Assert.AreSequenceEqual(new[] { "Login", "Building/b1/Menu" }, Paths(host), "Expected the page that was shown to be recorded, and the next one too.");
        Assert.AreEqual(1, announced, "Expected the next navigation to be announced.");
    }

    /// <summary>Follows what the window announces about its navigations.</summary>
    private static List<string> FollowStatus(NavigationTestHost host)
    {
        var events = new List<string>();
        host.Status.NavigationStarted += (_, route) => events.Add("started " + route.ToPath());
        host.Status.NavigationFinished += (_, response) => events.Add("finished " + response.Success);
        host.Status.NavigationFailed += (_, response) => events.Add("failed " + response.GetType().Name);
        return events;
    }

    [TestMethod]
    public async Task A_whole_route_must_be_announced_once()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var events = FollowStatus(host);

        await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Building/b1/Assets"));

        Assert.AreSequenceEqual(new[] { "started Building/b1/Assets", "finished True" }, events, "Expected one start and one end of the whole route.");
    }

    [TestMethod]
    public async Task A_whole_route_that_the_rules_refuse_before_anything_changes_must_be_announced()
    {
        var isAllowed = true;
        using var host = TestRoutes.CreateHost(
            new BuildingServer(),
            services => services.RemoveAll<IAuthorizationService>().AddSingleton<IAuthorizationService>(new PredicateAuthorizationService(_ => isAllowed)));
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var target = host.Root.ActualRoute.Take(2);
        var events = FollowStatus(host);
        isAllowed = false;

        await host.Root.NavigateToAsync(this, target);

        Assert.AreSequenceEqual(new[] { "started Building/b1", "finished False", "failed NavigationDeniedResponse" }, events, "Expected listeners to learn that the route was refused.");
    }

    [TestMethod]
    public async Task A_whole_route_whose_region_cannot_be_emptied_must_be_announced()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var events = FollowStatus(host);

        await host.Root.NavigateToAsync(this, host.Root.ActualRoute.Take(2));

        Assert.AreSequenceEqual(new[] { "started Building/b1", "finished False", "failed NavigationFailedResponse" }, events, "Expected listeners to learn that the page could not be removed.");
    }

    [TestMethod]
    public async Task The_retry_that_is_announced_for_a_failed_move_must_move_the_history()
    {
        var server = new BuildingServer();
        using var host = CreateHost(server);
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        await host.Root.NavigateRouteAsync(this, "Login");
        host.Plan.Intercept = (_, request) => request.NameSegment.Name == "Menu" ? new NavigationResult("The page cannot be shown") : null;
        NavigationFailedResponse? announced = null;
        host.Status.NavigationFailed += (_, failed) => announced = failed;
        await host.Root.GoBackAsync(this);
        host.Plan.Intercept = null;

        var response = await announced!.Retry!();

        Assert.IsTrue(response.Success, "Expected the retry to show the page.");
        Assert.AreEqual(0, host.Root.Journal.CurrentIndex, "Expected the retry of the announcement to go to the entry, as the one of the response does.");
    }

    [TestMethod]
    public async Task A_listener_of_the_history_that_throws_must_not_keep_the_change_of_the_route_from_being_announced()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        host.Root.Journal.Changed += (_, _) => throw new InvalidOperationException("The listener failed.");
        var announced = 0;
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (_, _) => announced++;

        await host.Root.NavigateRouteAsync(this, "Login");

        Assert.AreEqual(1, announced, "Expected the change of the route to be announced.");
    }

    [TestMethod]
    public void The_navigations_to_a_segment_must_throw_what_their_documentation_does_not_name()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());

        Assert.ThrowsExactly<InvalidOperationException>(() => { _ = host.Root.NavigateNestedSegmentAsync(this, "Menu").AsTask(); }, "Expected a region without a region inside it to be refused.");
        Assert.ThrowsExactly<Ecierge.Uno.Navigation.Routing.NestedSegmentMissingException>(() => { _ = host.Root.NavigateLocalSegmentAsync(this, "Nowhere").AsTask(); }, "Expected an unknown segment to be refused.");
        Assert.ThrowsExactly<Ecierge.Uno.Navigation.Routing.NestedSegmentMissingException>(() => { _ = host.Root.NavigateDialogSegmentAsync(this, "Nowhere").AsTask(); }, "Expected an unknown dialog to be refused.");
    }
}
