namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Tests.Doubles;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

/// <summary>
/// A navigation that was superseded, or that a newer one overtook, changes neither the pages, the services of the
/// regions nor the history.
/// </summary>
[TestClass, UnitTestCategory, NavigationTestCategory]
public class NavigationOwnershipTests
{
    public TestContext TestContext { get; set; } = null!;

    private static string[] Paths(NavigationTestHost host) => host.Root.Journal.Entries.Select(e => e.Path).ToArray();

    // The host allows everything by default, and a route that one service allows is allowed
    private static NavigationTestHost CreateHostWithRules(IAuthorizationService rules, bool dialogsInHistory = true, BuildingServer? server = null)
     => TestRoutes.CreateHost(
            server ?? new BuildingServer(),
            services => services.RemoveAll<IAuthorizationService>().AddSingleton(rules),
            options => options with { DialogsInHistory = dialogsInHistory });

    private static void RegisterDialogs(IViewRegistryBuilder views, INavigationDataRegistryBuilder data, IRouteRegistryBuilder routes)
    {
        views.Register(new ViewMap<PageView>());
        data.Register<BuildingMap>();
        routes.Register((v, d) => [
            new NameSegment(
                "Login",
                v[typeof(PageView)],
                nested: [new DialogSegment("Edit", v[typeof(PageView)], new DataSegment("EditedBuilding", d[typeof(Building)]))]),
            new DialogSegment("Welcome", v[typeof(PageView)]),
            new DialogSegment("News", v[typeof(PageView)])
        ]);
    }

    private sealed class ValueModel(INavigationData data)
    {
        public object? Id { get; } = data["id"];
    }

    [TestMethod]
    public async Task Going_back_while_the_rules_of_a_page_are_asked_must_not_create_that_page()
    {
        var rules = new TaskCompletionSource<bool>();
        var isHeld = false;
        using var host = CreateHostWithRules(
            new GatedAuthorizationService(route => isHeld && route.ToPath().EndsWith("Assets") ? rules.Task : null));
        await host.Root.NavigateRouteAsync(this, "Login");
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        isHeld = true;
        var pending = host.Root.NavigateRouteAsync(this, "Building/b1/Assets").AsTask();

        await host.Root.GoBackAsync(this);
        var pagesAfterBack = host.Plan.Navigated.Count;
        rules.SetResult(true);
        var response = await pending;

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation that was left to be given up.");
        Assert.HasCount(pagesAfterBack, host.Plan.Navigated, "Expected no page to be created after the move.");
        Assert.AreEqual("Login", host.Root.ActualRoute.ToPath(), "Expected the page of the move to stay.");
    }

    [TestMethod]
    [DataRow("Building/b1/Assets", "Login", true, DisplayName = "the next page is for a region that is gone")]
    [DataRow("Building/b1/Assets", "Login", false, DisplayName = "the next page is for a region that is gone and the rules refuse it")]
    [DataRow("Building/b1/Assets", "Building/b2/Menu", true, DisplayName = "the next page is for the region of another building")]
    [DataRow("Building/b1/Assets", "Building/b1/MyProperty", true, DisplayName = "the next page is for the region of a building that was shown again")]
    [DataRow("Building/b1", "Login", true, DisplayName = "the region to empty is gone")]
    [DataRow("Building/b1/Menu/!AddAsset", "Login", true, DisplayName = "the page below the dialog is gone")]
    [DataRow("Building/b1/Menu/!AddAsset", "Building/b1/Assets", true, DisplayName = "another page is shown where the dialog was to open")]
    public async Task A_route_whose_page_is_replaced_while_its_rules_are_asked_must_be_given_up(string target, string newer, bool isAllowed)
    {
        var rules = new TaskCompletionSource<bool>();
        using var host = CreateHostWithRules(new GatedAuthorizationService(route => route.ToPath() == target ? rules.Task : null));
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var failures = new List<NavigationFailedResponse>();
        host.Status.NavigationFailed += (_, failed) => failures.Add(failed);
        // Reading the text of a building adds its default page, and the target of the empty region ends at the building
        var route = target == "Building/b1" ? host.Root.ActualRoute.Take(2) : host.Root.ParseRoute(target);
        var pending = host.Root.NavigateToAsync(this, route).AsTask();
        await host.Root.NavigateRouteAsync(this, newer);

        rules.SetResult(isAllowed);
        var response = await pending;

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the route whose page is gone to be given up.");
        Assert.IsEmpty(failures, "Expected no error about a page that was left.");
        Assert.AreEqual(newer, host.Root.ActualRoute.ToPath(), "Expected the newer page to stay as it is.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Menu", newer }, Paths(host), "Expected the pages that were shown.");
    }

    [TestMethod]
    [DataRow("Building/b2/Menu", DisplayName = "the page is shown for another building")]
    [DataRow("Login", DisplayName = "another page is shown")]
    public async Task A_route_whose_page_is_replaced_while_it_waits_for_an_entity_must_not_hold_the_newer_page_back(string newer)
    {
        var stalled = new TaskCompletionSource<Building>();
        using var host = TestRoutes.CreateHost(new BuildingServer { Answer = id => id == "b1" ? stalled.Task : Task.FromResult(new Building(id, "Hall")) });
        await host.Root.NavigateRouteAsync(this, "Building/b3/Menu");
        var announced = new List<string>();
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (_, _) => announced.Add(host.Root.ActualRoute.ToPath());
        var pending = host.Root.NavigateRouteAsync(this, "Building/b1/Menu").AsTask();

        var shown = await host.Root.NavigateRouteAsync(this, newer);
        var response = await pending.WaitAsync(TimeSpan.FromSeconds(5), TestContext.CancellationToken);

        Assert.IsTrue(shown.Success, "Expected the newer page to be shown.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the route whose page is gone to be given up without waiting for its entity.");
        Assert.AreEqual(newer, host.Root.ActualRoute.ToPath(), "Expected the newer page to stay as it is.");
        Assert.AreSequenceEqual(new[] { "Building/b3/Menu", newer }, Paths(host), "Expected the newer page to be recorded.");
        Assert.AreSequenceEqual(new[] { newer }, announced, "Expected the newer page to be announced once.");
        Assert.IsTrue(host.Root.Journal.CanGoBack, "Expected the user to be able to go back to the page before.");
    }

    [TestMethod]
    public async Task A_dialog_must_not_open_when_the_region_below_it_shows_another_page_while_its_rules_are_asked()
    {
        const string Target = "Building/b1/Menu/!AddAsset";
        var rules = new TaskCompletionSource<bool>();
        using var host = CreateHostWithRules(new GatedAuthorizationService(route => route.ToPath() == Target ? rules.Task : null));
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var region = host.Root.ChildNavigator!;
        var pending = host.Root.NavigateToAsync(this, host.Root.ParseRoute(Target)).AsTask();
        await region.NavigateRouteAsync(this, "Assets");

        rules.SetResult(true);
        var response = await pending;

        Assert.AreSame(region, host.Root.ChildNavigator, "Expected the region of the building to stay.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the dialog of the page that was left to be given up.");
        Assert.AreEqual("Building/b1/Assets", host.Root.ActualRoute.ToPath(), "Expected no dialog over the newer page.");
    }

    [TestMethod]
    [DataRow("Building/b1/Assets", DisplayName = "the closing of the dialog over the page waits")]
    [DataRow("Building/b1", DisplayName = "the emptying of the region of the page waits")]
    public async Task A_route_whose_page_is_replaced_while_it_waits_for_the_user_interface_thread_must_be_given_up(string target)
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var building = host.Root.ActualRoute.Take(2);
        var isEmptied = target == "Building/b1";
        if (!isEmptied) await host.Root.ChildNavigator!.NavigateRouteAsync(this, "!AddAsset");
        var dispatcher = host.Services.GetRequiredService<ImmediateDispatcher>();
        var queue = new TaskCompletionSource();
        void HoldNext(object? sender, Routing.Route route)
        {
            host.Status.NavigationStarted -= HoldNext;
            dispatcher.HoldNextAction = queue.Task;
        }

        host.Status.NavigationStarted += HoldNext;
        dispatcher.HasThreadAccess = isEmptied;
        var pending = host.Root.NavigateToAsync(this, isEmptied ? building : host.Root.ParseRoute(target)).AsTask();
        dispatcher.HasThreadAccess = true;
        var shown = await host.Root.NavigateRouteAsync(this, "Login");

        queue.SetResult();
        var response = await pending;

        Assert.IsTrue(shown.Success, "Expected the newer page to be shown.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the route whose page is gone to be given up.");
        Assert.AreEqual("Login", host.Root.ActualRoute.ToPath(), "Expected the newer page to stay as it is.");
        Assert.AreEqual("Login", host.Root.Journal.Current!.Path, "Expected the entry of the page that is shown.");
    }

    [TestMethod]
    [DataRow("Building", DisplayName = "the view of the page with the region")]
    [DataRow("Menu", DisplayName = "the view of the page in the region")]
    public async Task A_page_that_another_one_replaces_before_its_view_is_loaded_must_be_given_up(string held)
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Login");
        var failures = new List<NavigationFailedResponse>();
        host.Status.NavigationFailed += (_, failed) => failures.Add(failed);
        // A view that is taken out before it is loaded never loads
        host.Plan.Loading = segment => segment.Name == held ? new TaskCompletionSource().Task : null;
        var replaced = host.Root.NavigateRouteAsync(this, "Building/b2/Menu").AsTask();
        host.Plan.Loading = null;

        await host.Root.NavigateRouteAsync(this, "Login");
        var response = await replaced.WaitAsync(TimeSpan.FromSeconds(5), TestContext.CancellationToken);
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation whose view was taken out to be given up.");
        Assert.IsEmpty(failures, "Expected no error about a page that another one replaced.");
        Assert.AreSequenceEqual(new[] { "Login", "Building/b1/Menu" }, Paths(host), "Expected the pages that are shown after it to be recorded.");
    }

    [TestMethod]
    public async Task A_page_whose_region_is_emptied_before_its_view_is_loaded_must_be_given_up()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var building = host.Root.ActualRoute.Take(2);
        host.Plan.Loading = segment => segment.Name == "Assets" ? new TaskCompletionSource().Task : null;
        var replaced = host.Root.ChildNavigator!.NavigateRouteAsync(this, "Assets").AsTask();

        await host.Root.NavigateToAsync(this, building);
        var response = await replaced.WaitAsync(TimeSpan.FromSeconds(5), TestContext.CancellationToken);

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation whose view was taken out to be given up.");
        Assert.AreEqual("Building/b1", host.Root.ActualRoute.ToPath(), "Expected the region to stay empty.");
        Assert.AreEqual("Building/b1", host.Root.Journal.Current!.Path, "Expected the entry of what is shown.");
    }

    [TestMethod]
    [DataRow(false, DisplayName = "a newer page is shown")]
    [DataRow(true, DisplayName = "the region is emptied")]
    public async Task A_page_that_waits_to_be_created_must_not_replace_what_a_newer_navigation_did(bool isEmptied)
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var building = host.Root.ActualRoute.Take(2);
        var region = (FakeNavigator)host.Root.ChildNavigator!;
        var dispatcher = host.Services.GetRequiredService<ImmediateDispatcher>();
        var queue = new TaskCompletionSource();
        void HoldNext(object? sender, Routing.Route route)
        {
            host.Status.NavigationStarted -= HoldNext;
            dispatcher.HoldNextAction = queue.Task;
        }

        // The older navigation is started on another thread, and its page waits for the thread of the user interface
        host.Status.NavigationStarted += HoldNext;
        dispatcher.HasThreadAccess = false;
        var older = region.NavigateRouteAsync(this, "Assets").AsTask();
        dispatcher.HasThreadAccess = true;
        if (isEmptied) await host.Root.NavigateToAsync(this, building);
        else await region.NavigateRouteAsync(this, "MyProperty");
        var expected = isEmptied ? "Building/b1" : "Building/b1/MyProperty";
        Assert.AreEqual(expected, host.Root.ActualRoute.ToPath(), "Expected the newer navigation not to wait for the older one.");

        queue.SetResult();
        var response = await older;

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the older navigation to be given up.");
        Assert.DoesNotContain("Assets", region.Requests.Select(request => request.NameSegment.Name), "Expected its page not to be created.");
        Assert.AreEqual(expected, host.Root.ActualRoute.ToPath(), "Expected what the newer navigation did to stay.");
        Assert.AreEqual(expected, host.Root.Journal.Current!.Path, "Expected the entry of what is shown.");
    }

    [TestMethod]
    public async Task A_region_to_empty_that_shows_another_page_after_the_rules_were_asked_must_keep_it()
    {
        var rules = new TaskCompletionSource<bool>();
        using var host = CreateHostWithRules(new GatedAuthorizationService(route => route.ToPath() == "Building/b1" ? rules.Task : null));
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var region = (FakeNavigator)host.Root.ChildNavigator!;
        var pending = host.Root.NavigateToAsync(this, host.Root.ActualRoute.Take(2)).AsTask();
        await region.NavigateRouteAsync(this, "Assets");

        rules.SetResult(true);
        var response = await pending;

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the route whose page is gone to be given up.");
        Assert.AreEqual(0, region.ClearCount, "Expected the region not to be emptied.");
        Assert.AreEqual("Building/b1/Assets", host.Root.ActualRoute.ToPath(), "Expected the newer page to stay as it is.");
        Assert.AreEqual("Building/b1/Assets", host.Root.Journal.Current!.Path, "Expected the entry of the page that is shown.");
    }

    [TestMethod]
    public async Task A_page_that_fails_must_keep_the_region_that_the_page_before_it_attached_meanwhile()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        var load = new TaskCompletionSource();
        var creation = new TaskCompletionSource();
        host.Plan.Loading = segment => segment.Name == TestRoutes.Building ? load.Task : null;
        host.Plan.Hold = (_, request) => request.NameSegment.Name == TestRoutes.Login ? creation.Task : null;
        var building = host.Root.NavigateRouteAsync(this, "Building/b1/Menu").AsTask();
        var login = host.Root.NavigateRouteAsync(this, "Login").AsTask();

        load.SetResult();
        await building;
        creation.SetException(new InvalidOperationException("The page cannot be created"));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => login);

        Assert.IsNotNull(host.Root.ChildNavigator, "Expected the region of the page that is shown to stay attached.");
        Assert.AreEqual("Building/b1/Menu", host.Root.ActualRoute.ToPath(), "Expected the page in the region to stay in the route.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Menu" }, Paths(host), "Expected the history to have what is shown.");
    }

    [TestMethod]
    public async Task A_page_that_fails_after_a_newer_page_was_shown_must_not_put_the_old_state_back()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        var creation = new TaskCompletionSource();
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        host.Plan.Hold = (_, request) => request.NameSegment.Name == TestRoutes.Login ? creation.Task : null;
        var pending = host.Root.NavigateRouteAsync(this, "Login").AsTask();
        await host.Root.NavigateRouteAsync(this, "Building/b2/Assets");

        creation.SetException(new InvalidOperationException("The page cannot be created"));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => pending);

        Assert.AreEqual("Building/b2/Assets", host.Root.ActualRoute.ToPath(), "Expected the newer page to stay.");
    }

    [TestMethod]
    public async Task A_page_that_fails_after_an_older_page_was_shown_must_keep_the_region_of_the_older_page()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        var older = new TaskCompletionSource();
        var newer = new TaskCompletionSource();
        host.Plan.Hold = (_, request) => request.NameSegment.Name switch
        {
            TestRoutes.Building => older.Task,
            TestRoutes.Login => newer.Task,
            _ => null
        };
        var building = host.Root.NavigateRouteAsync(this, "Building/b1/Menu").AsTask();
        var login = host.Root.NavigateRouteAsync(this, "Login").AsTask();

        older.SetResult();
        await building;
        newer.SetException(new InvalidOperationException("The page cannot be created"));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => login);

        Assert.AreEqual("Building/b1/Menu", host.Root.ActualRoute.ToPath(), "Expected the pages of the older navigation, which are shown, to stay in the route.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Menu" }, Paths(host), "Expected the history to have what is shown.");
    }

    [TestMethod]
    public async Task A_page_that_the_user_opens_while_a_longer_route_waits_for_the_entity_must_stay()
    {
        var answer = new TaskCompletionSource<Building>();
        using var host = TestRoutes.CreateHost(new BuildingServer { Answer = _ => answer.Task });
        var first = host.Root.NavigateRouteAsync(this, "Building/b1/Assets").AsTask();

        var clicked = host.Root.ChildNavigator!.NavigateRouteAsync(this, "Menu").AsTask();
        answer.SetResult(new Building("b1", "Hall"));
        await Task.WhenAll(first, clicked);

        Assert.AreEqual("Building/b1/Menu", host.Root.ActualRoute.ToPath(), "Expected the page that the user opened last.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Menu" }, Paths(host), "Expected only the page that the user opened last.");
    }

    [TestMethod]
    public async Task A_page_that_the_user_opens_while_the_view_of_a_longer_route_loads_must_stay()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        var view = new TaskCompletionSource();
        host.Plan.Loading = segment => segment.Name == TestRoutes.Building ? view.Task : null;
        var first = host.Root.NavigateRouteAsync(this, "Building/b1/Assets").AsTask();
        // The control of the region is there before the whole view has been loaded, as the sidebar of a shell
        var region = host.Root.AttachRegion();

        var clicked = region.NavigateRouteAsync(this, "Menu").AsTask();
        host.Plan.ChildNavigatorType = _ => null;
        view.SetResult();
        await Task.WhenAll(first, clicked);

        Assert.IsInstanceOfType<NavigationSupersededResponse>(await first, "Expected the rest of the route to be given up.");
        Assert.AreEqual("Building/b1/Menu", host.Root.ActualRoute.ToPath(), "Expected the page that the user opened last.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Menu" }, Paths(host), "Expected only the page that the user opened last.");
    }

    [TestMethod]
    public async Task A_page_that_is_shown_without_its_entity_after_another_page_must_be_recorded()
    {
        var rules = new TaskCompletionSource<bool>();
        var server = new BuildingServer { Answer = _ => Task.FromException<Building>(new HttpRequestException("The server is down")) };
        using var host = CreateHostWithRules(
            new GatedAuthorizationService(route => route.ToPath().StartsWith("Building/b2") ? rules.Task : null),
            server: server);
        var building = host.Root.NavigateRouteAsync(this, "Building/b2/Menu").AsTask();
        await host.Root.NavigateRouteAsync(this, "Login");

        rules.SetResult(true);
        var response = await building;

        Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the page below the building to need the building.");
        Assert.AreEqual("Building/b2", host.Root.ActualRoute.ToPath(), "Expected the page of the building to be shown.");
        Assert.AreSequenceEqual(new[] { "Building/b2" }, Paths(host), "Expected the route that is shown, not the one that it replaced.");
    }

    /// <summary>
    /// A host where the end of Login makes its listener start the navigation to a building, as a page that goes on after
    /// the sign-in does. The building loads when the test says so.
    /// </summary>
    private static (NavigationTestHost Host, TaskCompletionSource<Building> Load, List<Task<NavigationResponse>> Started) CreateHostThatGoesOnAfterLogin()
    {
        var load = new TaskCompletionSource<Building>();
        var host = TestRoutes.CreateHost(new BuildingServer { Answer = _ => load.Task });
        var started = new List<Task<NavigationResponse>>();
        host.Status.NavigationFinished += (_, response) =>
        {
            if (response.Success && response.Route.ToPath() == TestRoutes.Login)
                started.Add(host.Root.NavigateRouteAsync(host, "Building/b2/Menu").AsTask());
        };
        return (host, load, started);
    }

    [TestMethod]
    public async Task A_navigation_that_the_listener_of_an_end_starts_and_that_fails_must_not_replace_the_route_that_succeeded()
    {
        var (host, load, started) = CreateHostThatGoesOnAfterLogin();
        using var _ = host;
        await host.Root.NavigateRouteAsync(this, "Login");

        load.SetException(new HttpRequestException("The server is down"));
        var response = await Assert.ContainsSingle(started);

        Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the page below the building to need the building.");
        Assert.AreSequenceEqual(new[] { "Login", "Building/b2" }, Paths(host), "Expected the route of Login, and then the page that the navigation of the listener has shown.");
    }

    [TestMethod]
    public async Task A_navigation_that_the_listener_of_an_end_starts_and_that_fails_must_announce_the_region_that_succeeded()
    {
        var (host, load, started) = CreateHostThatGoesOnAfterLogin();
        using var _ = host;
        var announced = new List<RouteChangedEventArgs>();
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (_, args) => announced.Add(args);
        await host.Root.NavigateRouteAsync(this, "Login");

        load.SetException(new HttpRequestException("The server is down"));
        await Assert.ContainsSingle(started);

        Assert.HasCount(2, announced, "Expected one announcement for Login and one for the navigation that the listener started.");
        Assert.AreEqual(TestRoutes.Login, announced[0].Response!.Route.ToPath(), "Expected the response of the navigation that succeeded.");
        Assert.AreSame(host.Root, announced[0].Navigator, "Expected the region where Login was shown, not the one of the pages that the listener started to create.");
        Assert.IsInstanceOfType<NavigationFailedResponse>(announced[1].Response, "Expected the failure of the navigation that the listener started.");
    }

    [TestMethod]
    public async Task A_page_that_the_listener_of_an_end_shows_must_be_recorded_after_the_page_that_ended()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        Task<NavigationResponse>? next = null;
        host.Status.NavigationFinished += (_, response) =>
        {
            if (response.Route.ToPath() == TestRoutes.Login)
                next = host.Root.NavigateRouteAsync(this, "Building/b1/Menu").AsTask();
        };

        await host.Root.NavigateRouteAsync(this, "Login");
        await next!;

        Assert.AreSequenceEqual(new[] { "Login", "Building/b1/Menu" }, Paths(host), "Expected the pages in the order in which they were shown.");
        Assert.AreEqual(1, host.Root.Journal.CurrentIndex, "Expected the history to be at the page that is shown.");
    }

    [TestMethod]
    public async Task A_listener_of_an_end_that_goes_back_must_find_the_page_that_ended_in_the_history()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Login");
        Task<NavigationResponse>? back = null;
        host.Status.NavigationFinished += (_, response) =>
        {
            if (response.Route.ToPath() == "Building/b1/Menu")
                back = host.Root.GoBackAsync(this).AsTask();
        };

        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var response = await back!;

        Assert.IsTrue(response.Success, "Expected the page before the one that ended to be found.");
        Assert.AreEqual(TestRoutes.Login, host.Root.ActualRoute.ToPath(), "Expected the page before to be shown.");
        Assert.AreSequenceEqual(new[] { "Login", "Building/b1/Menu" }, Paths(host), "Expected both pages to be kept.");
        Assert.AreEqual(0, host.Root.Journal.CurrentIndex, "Expected the history to be at the page that is shown.");
    }

    [TestMethod]
    public async Task A_dialog_that_the_listener_of_an_end_closes_must_not_stay_the_current_entry()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        host.Status.NavigationFinished += (_, _) => (host.Root.LeafNavigator as FakeDialogNavigator)?.CloseByUser();

        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu/!AddAsset");

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu", "Building/b1/Menu/!AddAsset" }, Paths(host), "Expected the page and the dialog that were shown.");
        Assert.AreEqual(0, host.Root.Journal.CurrentIndex, "Expected the history to move back to the page when the dialog was closed.");
    }

    [TestMethod]
    public async Task A_reset_that_is_refused_after_a_push_must_not_lose_the_push()
    {
        var rules = new TaskCompletionSource<bool>();
        using var host = CreateHostWithRules(
            new GatedAuthorizationService(route => route.ToPath().StartsWith("Building/b2") ? rules.Task : null));
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var reset = host.Root.NavigateRouteAsync(this, "Building/b2/Menu", historyMode: HistoryMode.Reset).AsTask();
        await host.Root.NavigateRouteAsync(this, "Login");

        rules.SetResult(false);
        var response = await reset;

        Assert.IsInstanceOfType<NavigationDeniedResponse>(response, "Expected the reset to be refused.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Menu", "Login" }, Paths(host), "Expected the page that is shown to be recorded.");
    }

    [TestMethod]
    public async Task A_reset_that_is_refused_while_a_push_is_under_way_must_not_clear_the_history()
    {
        var rules = new TaskCompletionSource<bool>();
        var creation = new TaskCompletionSource();
        using var host = CreateHostWithRules(
            new GatedAuthorizationService(route => route.ToPath().StartsWith("Building/b2") ? rules.Task : null));
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var reset = host.Root.NavigateRouteAsync(this, "Building/b2/Menu", historyMode: HistoryMode.Reset).AsTask();
        host.Plan.Hold = (_, request) => request.NameSegment.Name == TestRoutes.Login ? creation.Task : null;
        var push = host.Root.NavigateRouteAsync(this, "Login").AsTask();

        rules.SetResult(false);
        await reset;
        creation.SetResult();
        await push;

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu", "Login" }, Paths(host), "Expected a reset that was refused to leave the history.");
    }

    [TestMethod]
    public async Task A_page_that_waits_to_be_recorded_must_come_before_the_page_that_ends_after_it()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        var dispatcher = host.Services.GetRequiredService<ImmediateDispatcher>();
        var queue = new TaskCompletionSource();
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        dispatcher.HoldNextAction = queue.Task;
        var waiting = host.Root.NavigateRouteAsync(this, "Building/b1/Assets").AsTask();

        await host.Root.NavigateRouteAsync(this, "Login");
        queue.SetResult();
        await waiting;

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu", "Building/b1/Assets", "Login" }, Paths(host), "Expected each page that was shown, in order.");
        Assert.AreEqual(2, host.Root.Journal.CurrentIndex, "Expected the position of the page that is shown.");
    }

    [TestMethod]
    public async Task Going_back_after_a_reset_that_waits_to_be_recorded_must_find_nothing_to_go_back_to()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        var dispatcher = host.Services.GetRequiredService<ImmediateDispatcher>();
        var queue = new TaskCompletionSource();
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        await host.Root.NavigateRouteAsync(this, "Login");
        dispatcher.HoldNextAction = queue.Task;
        var reset = host.Root.NavigateRouteAsync(this, "Building/b1/Assets", historyMode: HistoryMode.Reset).AsTask();

        var back = await host.Root.GoBackAsync(this);
        queue.SetResult();
        await reset;

        Assert.IsInstanceOfType<NavigationFailedResponse>(back, "Expected nothing to go back to.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Assets" }, Paths(host), "Expected the page that is shown to be the only entry.");
    }

    [TestMethod]
    public async Task A_page_below_an_entity_that_is_reloaded_meanwhile_must_wait_for_the_new_attempt()
    {
        var first = new TaskCompletionSource<Building>();
        var second = new TaskCompletionSource<Building>();
        var attempts = 0;
        var server = new BuildingServer { Answer = _ => ++attempts == 1 ? first.Task : second.Task };
        using var host = TestRoutes.CreateHost(server);
        INavigationEntity? entity = null;
        host.Status.EntityLoading += (_, args) => entity ??= args.Entity;
        var pending = host.Root.NavigateRouteAsync(this, "Building/b1/Menu").AsTask();

        _ = entity!.ReloadAsync();
        first.SetResult(new Building("b1", "Hall"));
        var shownBeforeTheReload = host.Root.ActualRoute.ToPath();
        second.SetResult(new Building("b1", "Hall"));
        var response = await pending;

        Assert.DoesNotContain("Menu", shownBeforeTheReload, "Expected the page not to be created without its entity.");
        Assert.IsTrue(response.Success, "Expected the page to be shown after the new attempt.");
    }

    [TestMethod]
    public async Task A_subscriber_that_throws_must_not_stop_the_others_from_hearing_of_a_retry()
    {
        var attempts = 0;
        var entity = new NavigationEntity<Building>(
            "b1",
            id => ++attempts == 1
                ? Task.FromException<Building>(new HttpRequestException("The server is down"))
                : Task.FromResult(new Building(id, "Hall")));
        await Assert.ThrowsExactlyAsync<HttpRequestException>(() => entity.GetAsync());
        var heard = 0;
        entity.Changed += (_, _) => throw new InvalidOperationException("The subscriber failed");
        entity.Changed += (_, _) => heard++;

        var building = await entity.GetAsync();

        Assert.AreEqual("b1", building.Id, "Expected the retry to load the entity.");
        Assert.AreEqual(1, heard, "Expected the other subscriber to be told.");
    }

    [TestMethod]
    public async Task A_page_without_a_region_must_not_be_replaced_by_the_page_below_it()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer(), configureOptions: options => options with { RegionTimeout = TimeSpan.Zero });
        var childOf = host.Plan.ChildNavigatorType;
        host.Plan.ChildNavigatorType = segment => segment.Name == "Details" ? null : childOf(segment);

        var response = await host.Root.NavigateRouteAsync(this, "Building/b1/Details/Floors");

        Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the navigation to fail.");
        Assert.AreEqual("Building/b1/Details", host.Root.ActualRoute.ToPath(), "Expected the page without a region to stay.");
    }

    [TestMethod]
    public async Task A_reset_to_the_page_that_is_shown_must_clear_the_history()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        await host.Root.NavigateRouteAsync(this, "Login");

        var response = await host.Root.NavigateToAsync(this, host.Root.ActualRoute, HistoryMode.Reset);

        Assert.IsTrue(response.Success, "Expected the reset to succeed.");
        Assert.AreSequenceEqual(new[] { "Login" }, Paths(host), "Expected the page to be the only entry.");
    }

    [TestMethod]
    public async Task Going_back_to_a_page_that_is_refused_must_not_close_the_dialog()
    {
        var isLoginRefused = false;
        using var host = CreateHostWithRules(
            new PredicateAuthorizationService(route => !isLoginRefused || route.ToPath() != "Login"));
        await host.Root.NavigateRouteAsync(this, "Login");
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu/!AddAsset");
        isLoginRefused = true;

        var response = await host.Root.GoBackAsync(this, 2);

        Assert.IsInstanceOfType<NavigationDeniedResponse>(response, "Expected the move to be refused.");
        Assert.EndsWith("!AddAsset", host.Root.ActualRoute.ToPath(), "Expected the dialog to stay open.");
        Assert.AreEqual(2, host.Root.Journal.CurrentIndex, "Expected the position to stay at the dialog.");
    }

    [TestMethod]
    public async Task A_page_that_fails_after_its_dialog_was_closed_must_not_leave_the_history_at_the_dialog()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Login");
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu/!AddAsset");
        host.Plan.Intercept = (_, request) => request.NameSegment.Name == TestRoutes.Login ? new NavigationResult("No page") : null;

        var response = await host.Root.GoBackAsync(this, 2);

        Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the move to fail.");
        Assert.AreEqual("Building/b1/Menu", host.Root.ActualRoute.ToPath(), "Expected the page below the dialog to stay.");
        Assert.AreEqual("Building/b1/Menu", host.Root.Journal.Current!.Path, "Expected the entry of what is shown.");
    }

    [TestMethod]
    public async Task A_page_that_fails_after_a_dialog_that_waits_to_be_recorded_was_closed_must_not_leave_the_history_at_the_dialog()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        var queue = new TaskCompletionSource();
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        host.Plan.Intercept = (_, request) => request.NameSegment.Name == TestRoutes.Login ? new NavigationResult("No page") : null;
        host.Services.GetRequiredService<ImmediateDispatcher>().HoldNextAction = queue.Task;
        var opening = host.Root.ChildNavigator!.NavigateRouteAsync(this, "!AddAsset").AsTask();

        var response = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Login"));
        queue.SetResult();
        await opening;

        Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the page not to be shown.");
        Assert.AreEqual("Building/b1/Menu", host.Root.Journal.Current!.Path, "Expected the entry of what is shown.");
    }

    [TestMethod]
    public async Task A_dialog_with_data_must_be_opened_as_a_dialog()
    {
        using var host = NavigationTestHost.Create(RegisterDialogs, services => services.AddSingleton(new BuildingServer()));

        var response = await host.Root.NavigateRouteAsync(this, "Login/!Edit/b1");

        Assert.IsTrue(response.Success, "Expected the dialog to be opened.");
        Assert.IsInstanceOfType<FakeDialogNavigator>(host.Root.LeafNavigator, "Expected a navigator of a dialog.");
        Assert.AreEqual("Login/!Edit/b1", host.Root.ActualRoute.ToPath(), "Expected the value in the route.");
        Assert.IsInstanceOfType<INavigationEntity>(host.Root.ActualRoute.Data["EditedBuilding"], "Expected the handle of the entity.");
    }

    [TestMethod]
    public async Task The_value_of_a_dialog_without_a_data_map_must_reach_the_view_model()
    {
        using var host = NavigationTestHost.Create(
            (views, _, routes) =>
            {
                views.Register(new ViewMap<PageView, ValueModel>());
                routes.Register((v, _) => [new DialogSegment("Edit", v[typeof(PageView)], new DataSegment("id", null))]);
            });

        await host.Root.NavigateRouteAsync(this, "!Edit/42");

        var model = ((FakeDialogNavigator)host.Root.LeafNavigator).ViewModel as ValueModel;
        Assert.IsNotNull(model, "Expected the view model of the dialog.");
        Assert.AreEqual("42", model.Id, "Expected the value of the route, as the view model of a page gets it.");
    }

    [TestMethod]
    public async Task Closing_a_dialog_that_was_opened_after_another_one_without_a_page_must_move_the_history_back()
    {
        using var host = NavigationTestHost.Create(RegisterDialogs);
        await host.Root.NavigateRouteAsync(this, "!Welcome");
        await host.Root.NavigateToAsync(this, host.Root.ParseRoute("!News"));

        ((FakeDialogNavigator)host.Root.LeafNavigator).CloseByUser();

        Assert.AreEqual("!Welcome", host.Root.Journal.Current!.Path, "Expected the dialog that is gone not to stay the current entry.");
        Assert.IsTrue(host.Root.Journal.CanGoForward, "Expected the dialog to be available through Forward.");
    }

    [TestMethod]
    public async Task Closing_the_only_dialog_of_a_window_without_a_page_must_empty_the_history()
    {
        using var host = NavigationTestHost.Create(RegisterDialogs, configureOptions: options => options with { DialogsInHistory = true });
        await host.Root.NavigateRouteAsync(this, "!Welcome");

        ((FakeDialogNavigator)host.Root.LeafNavigator).CloseByUser();

        Assert.IsEmpty(Paths(host), "Expected no entry of a dialog that is gone.");
    }

    [TestMethod]
    public void A_value_that_is_not_the_entity_must_leave_an_optional_parameter_to_its_default()
    {
        INavigationDataMap map = new BuildingMap(new BuildingServer());
        var data = NavigationData.Empty.Add(TestRoutes.BuildingData, 42);

        var isFound = map.TryGetEntity(data, TestRoutes.BuildingData, out var value);

        Assert.IsFalse(isFound, "Expected the value of another type not to count.");
        Assert.IsNull(value, "Expected no value.");
    }

    [TestMethod]
    [DataRow(true, DisplayName = "a route that was read from text")]
    [DataRow(false, DisplayName = "a route that was put together")]
    public async Task The_value_of_a_dialog_without_a_data_map_must_reach_the_page_inside_it(bool isText)
    {
        using var host = NavigationTestHost.Create(
            (views, _, routes) =>
            {
                views.Register(new ViewMap<PageView>());
                routes.Register((v, _) => [
                    new DialogSegment("Edit", v[typeof(PageView)], new DataSegment("id", null, true, new NameSegment("Details", v[typeof(PageView)])))
                ]);
            });
        var edit = host.Services.GetRequiredService<IRouteRegistry>().RootSegment["Edit"];
        var route = isText
            ? host.Root.ParseRoute("!Edit/42/Details")
            : Routing.Route.Empty.Add(edit.DataSegment!, "42").Add(edit.DataSegment!.Nested[0]);

        var response = await host.Root.NavigateRouteAsync(this, route);

        Assert.IsTrue(response.Success, "Expected the page inside the dialog to be shown.");
        var (_, request) = Assert.ContainsSingle(host.Plan.Navigated);
        Assert.IsTrue(request.Route.Data.TryGetValue("id", out var value), "Expected the page to find the value of the dialog.");
        Assert.AreEqual("42", value, "Expected the value of the route.");
    }

    [TestMethod]
    public async Task A_page_in_a_region_that_was_attached_under_a_dialog_must_be_given_up_when_the_page_around_is_replaced()
    {
        using var host = NavigationTestHost.Create((views, _, routes) =>
        {
            views.Register(new ViewMap<PageView>());
            routes.Register((v, _) => [
                new NameSegment("Page", v[typeof(PageView)], nested: [new NameSegment("Inner", v[typeof(PageView)]), new DialogSegment("Edit", v[typeof(PageView)])]),
                new NameSegment("Other", v[typeof(PageView)])
            ]);
        });
        host.Plan.ChildNavigatorType = _ => null;
        await host.Root.NavigateRouteAsync(this, "Page/!Edit");
        host.Plan.ChildNavigatorType = segment => segment.Name == "Page" ? typeof(FakeNavigator) : null;
        var region = host.Root.AttachRegion();
        host.Plan.Loading = segment => segment.Name == "Inner" ? new TaskCompletionSource().Task : null;
        var inner = region.NavigateRouteAsync(this, "Inner").AsTask();

        await host.Root.NavigateRouteAsync(this, "Other");
        var response = await inner.WaitAsync(TimeSpan.FromSeconds(2), TestContext.CancellationToken);

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation whose page is gone to be given up.");
    }

    [TestMethod]
    public async Task A_region_to_empty_that_shows_its_page_again_after_the_rules_were_asked_must_keep_it()
    {
        var rules = new TaskCompletionSource<bool>();
        using var host = CreateHostWithRules(new GatedAuthorizationService(route => route.ToPath() == "Building/b1" ? rules.Task : null));
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var region = (FakeNavigator)host.Root.ChildNavigator!;
        var pending = host.Root.NavigateToAsync(this, host.Root.ActualRoute.Take(2)).AsTask();
        await region.NavigateRouteAsync(this, "Menu");

        rules.SetResult(true);
        var response = await pending;

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the route whose page is gone to be given up.");
        Assert.AreEqual(0, region.ClearCount, "Expected the region not to be emptied.");
        Assert.AreEqual("Building/b1/Menu", host.Root.ActualRoute.ToPath(), "Expected the newer page to stay as it is.");
    }
}
