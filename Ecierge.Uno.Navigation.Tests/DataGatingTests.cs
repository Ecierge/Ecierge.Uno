namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Tests.Doubles;

using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// The pages below a data segment need the entity of the segment. A page is created after the entity has loaded, a
/// load that fails ends the navigation with an error and a retry, and a retry after the cause is gone loads again.
/// </summary>
[TestClass, UnitTestCategory, NavigationTestCategory]
public class DataGatingTests
{
    private const string BuildingInfo = "BuildingInfo";

    public TestContext TestContext { get; set; } = null!;

    private static FakeNavigator Layout(NavigationTestHost host)
    {
        var layout = host.Root.ChildNavigator as FakeNavigator;
        Assert.IsNotNull(layout, "Expected the building page to have attached the region of its pages.");
        return layout;
    }

    [TestMethod]
    public async Task Pages_below_a_data_segment_must_wait_until_the_entity_is_loaded()
    {
        var answer = new TaskCompletionSource<Building>();
        var server = new BuildingServer { Answer = _ => answer.Task };
        using var host = TestRoutes.CreateHost(server);

        var navigation = host.Root.NavigateRouteAsync(this, "Building/b1/Menu").AsTask();

        Assert.IsFalse(navigation.IsCompleted, "Expected the navigation to wait for the building.");
        Assert.AreEqual("Building", Assert.ContainsSingle(host.Root.Requests).NameSegment.Name, "Expected the building page to be created at once, so that it can show its progress.");
        Assert.IsEmpty(Layout(host).Requests, "Expected no page below the building before the building is loaded.");

        answer.SetResult(new Building("b1", "Hall"));
        var response = await navigation;

        Assert.IsTrue(response.Success, "Expected the navigation to succeed after the building loaded.");
        Assert.AreEqual("Menu", Assert.ContainsSingle(Layout(host).Requests).NameSegment.Name, "Expected the page to be created after the load.");
        Assert.ContainsSingle(server.Requests, "Expected one request for the building, whoever reads it.");
    }

    [TestMethod]
    public async Task A_navigation_that_waits_for_an_entity_must_announce_it()
    {
        var answer = new TaskCompletionSource<Building>();
        using var host = TestRoutes.CreateHost(new BuildingServer { Answer = _ => answer.Task });
        NavigationEntityLoadingEventArgs? announced = null;
        host.Status.EntityLoading += (_, args) => announced = args;

        var navigation = host.Root.NavigateRouteAsync(this, "Building/b1/Menu").AsTask();

        Assert.IsNotNull(announced, "Expected a page that shows progress to be told what is awaited.");
        Assert.AreEqual("b1", announced.Entity.Primitive, "Expected the entity of the building.");
        Assert.IsFalse(announced.Task.IsCompleted, "Expected the task to be pending while the building loads.");

        answer.SetResult(new Building("b1", "Hall"));
        await navigation;
        Assert.IsTrue(announced.Task.IsCompletedSuccessfully, "Expected the task to follow the load.");
    }

    [TestMethod]
    public async Task A_loaded_entity_must_not_be_announced_or_awaited()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        var announced = 0;
        host.Status.EntityLoading += (_, _) => announced++;

        var response = await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");

        Assert.IsTrue(response.Success, "Expected the navigation to succeed.");
        Assert.AreEqual(0, announced, "Expected the building, which loaded at once, not to be announced.");
    }

    [TestMethod]
    [DataRow(false, DisplayName = "on the thread of the user interface")]
    [DataRow(true, DisplayName = "off the thread of the user interface")]
    public async Task A_listener_of_a_wait_for_an_entity_that_fails_must_fail_the_navigation(bool isCalledFromAnotherThread)
    {
        var answer = new TaskCompletionSource<Building>();
        using var host = TestRoutes.CreateHost(new BuildingServer { Answer = _ => answer.Task });
        var dispatcher = host.Services.GetRequiredService<ImmediateDispatcher>();
        dispatcher.HasThreadAccess = !isCalledFromAnotherThread;
        var failure = new InvalidOperationException("The listener failed.");
        host.Status.EntityLoading += (_, _) => throw failure;

        var navigation = host.Root.NavigateRouteAsync(this, "Building/b1/Menu").AsTask();
        answer.SetResult(new Building("b1", "Hall"));
        var response = await navigation;

        Assert.IsEmpty(dispatcher.Unhandled, "Expected no exception to be left for the thread of the user interface, where nobody catches it.");
        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the navigation to fail.");
        Assert.AreSame(failure, failed.Error, "Expected the failure of the listener to be reported.");
    }

    [TestMethod]
    public async Task A_failed_load_must_end_the_navigation_with_the_error_and_a_retry()
    {
        var server = new BuildingServer { IsDown = true };
        using var host = TestRoutes.CreateHost(server);

        var response = await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");

        var failed = response as NavigationFailedResponse;
        Assert.IsNotNull(failed, "Expected a failure, not a page that is created without its building.");
        Assert.IsNotInstanceOfType<NavigationDeniedResponse>(failed, "Expected a load that failed not to look like a refusal.");
        Assert.IsInstanceOfType<HttpRequestException>(failed.Error, "Expected the failure of the load to be reported.");
        Assert.IsNotNull(failed.Retry, "Expected the navigation to be repeatable.");
        Assert.AreEqual("Building/b1/Menu", failed.RequestedRoute!.ToPath(), "Expected the whole requested route to be kept for the retry.");
        Assert.AreEqual("Building/b1", failed.Route.ToPath(), "Expected the route up to the page that could not be created.");
        Assert.IsEmpty(Layout(host).Requests, "Expected no page to be created without the building.");
    }

    [TestMethod]
    public async Task A_failed_load_of_a_navigation_below_the_page_of_the_entity_must_give_the_route_from_the_root()
    {
        var server = new BuildingServer { IsDown = true };
        using var host = TestRoutes.CreateHost(server);
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var layout = Layout(host);

        var response = await layout.NavigateLocalSegmentAsync(this, "Assets");

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the page not to open without the building.");
        Assert.AreEqual("Building/b1", failed.Route.ToPath(), "Expected the route up to the page that could not be created, as for a navigation from the root.");
        Assert.AreEqual("Building/b1/Assets", failed.RequestedRoute!.ToPath(), "Expected the whole requested route.");
    }

    [TestMethod]
    public async Task A_failed_load_in_a_dialog_must_give_the_route_from_the_root_through_the_pages_below_the_dialog()
    {
        using var host = NavigationTestHost.Create(
            (views, data, routes) =>
            {
                views.Register(new ViewMap<PageView>());
                data.Register<BuildingMap>();
                routes.Register((v, d) => [
                    new NameSegment("Login", v[typeof(PageView)]),
                    new DialogSegment(
                        "Edit",
                        v[typeof(PageView)],
                        new DataSegment(BuildingInfo, d[typeof(Building)], true, new NameSegment("Name", v[typeof(PageView)])))
                ]);
            },
            services => services.AddSingleton(new BuildingServer { IsDown = true }));
        await host.Root.NavigateRouteAsync(this, "Login");

        var response = await host.Root.NavigateRouteAsync(this, "!Edit/b1/Name");

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the page inside the dialog not to open without the building.");
        Assert.AreEqual("Login/!Edit/b1", failed.Route.ToPath(), "Expected the page below the dialog in the route up to the page that could not be created.");
    }

    [TestMethod]
    public async Task A_failed_navigation_must_raise_NavigationFailed_after_NavigationFinished()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer { IsDown = true });
        var events = new List<string>();
        host.Status.NavigationFinished += (_, response) => events.Add("finished " + response.Success);
        host.Status.NavigationFailed += (_, response) => events.Add("failed " + response.Error?.Message);

        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");

        Assert.AreSequenceEqual(new[] { "finished False", "failed The server is down" }, events, "Expected listeners to learn of the failure and its cause.");
    }

    [TestMethod]
    public async Task A_listener_of_the_end_that_throws_must_not_keep_the_failure_from_the_listeners_of_failures()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer { IsDown = true });
        var failures = new List<string?>();
        host.Status.NavigationFinished += (_, _) => throw new InvalidOperationException("The listener failed");
        host.Status.NavigationFailed += (_, response) => failures.Add(response.Error?.Message);

        var error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(async () => await host.Root.NavigateRouteAsync(this, "Building/b1/Menu"));

        Assert.AreEqual("The listener failed", error.Message, "Expected whoever navigates to learn that the listener failed.");
        Assert.AreSequenceEqual(new[] { "The server is down" }, failures, "Expected the failure to be shown all the same.");
    }

    [TestMethod]
    public async Task Retry_after_the_server_is_back_must_load_the_building_again_and_open_the_page()
    {
        var server = new BuildingServer { IsDown = true };
        using var host = TestRoutes.CreateHost(server);
        var failed = (NavigationFailedResponse)await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        server.IsDown = false;

        var response = await failed.Retry!();

        Assert.IsTrue(response.Success, "Expected the retry to succeed once the server is back.");
        Assert.AreEqual(NavigationMode.Refresh, response.Mode, "Expected the retry to be told apart from a new navigation.");
        Assert.AreEqual("Menu", Assert.ContainsSingle(Layout(host).Requests).NameSegment.Name, "Expected the page that failed to open to be created now.");
        Assert.ContainsSingle(host.Root.Requests, "Expected the building page to stay as it was: the retry does not create it again.");
    }

    [TestMethod]
    public async Task Pages_opened_after_the_recovery_must_share_the_loaded_entity_without_another_request()
    {
        var server = new BuildingServer { IsDown = true };
        using var host = TestRoutes.CreateHost(server);
        var failed = (NavigationFailedResponse)await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        server.IsDown = false;
        await failed.Retry!();
        var requestsAfterRecovery = server.Requests.Count;
        var layout = Layout(host);

        var response = await layout.NavigateLocalSegmentAsync(this, "Assets");

        Assert.IsTrue(response.Success, "Expected the next page to open.");
        Assert.HasCount(requestsAfterRecovery, server.Requests, "Expected the building that was loaded not to be requested again.");
        var menu = layout.Requests[0].Route.Data[BuildingInfo];
        var assets = layout.Requests[1].Route.Data[BuildingInfo];
        Assert.AreSame(menu, assets, "Expected both pages to receive the same handle of the building.");
        Assert.IsTrue(((INavigationEntity)assets).TryGetLoadedEntity(out var loaded), "Expected the building to be loaded.");
        Assert.AreEqual("b1", ((Building)loaded).Id, "Expected the page to receive the building that loaded after the recovery, not the failed attempt.");
    }

    [TestMethod]
    public async Task A_page_opened_while_the_server_is_still_down_must_fail_and_open_once_it_is_back()
    {
        var server = new BuildingServer { IsDown = true };
        using var host = TestRoutes.CreateHost(server);
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var layout = Layout(host);

        var whileDown = await layout.NavigateLocalSegmentAsync(this, "Assets");
        server.IsDown = false;
        var afterRecovery = await layout.NavigateLocalSegmentAsync(this, "Assets");

        Assert.IsInstanceOfType<NavigationFailedResponse>(whileDown, "Expected the page not to open without the building.");
        Assert.IsTrue(afterRecovery.Success, "Expected the same navigation to succeed with no refresh of the building page: the handle loads itself again.");
        Assert.AreEqual("Assets", Assert.ContainsSingle(layout.Requests).NameSegment.Name, "Expected only the page that could be created to be navigated.");
    }

    [TestMethod]
    public async Task A_second_failed_retry_must_fail_again_and_stay_repeatable()
    {
        var server = new BuildingServer { IsDown = true };
        using var host = TestRoutes.CreateHost(server);
        var first = (NavigationFailedResponse)await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");

        var second = await first.Retry!() as NavigationFailedResponse;

        Assert.IsNotNull(second, "Expected the retry to fail while the server is down.");
        Assert.IsNotNull(second.Retry, "Expected the failed retry to be repeatable too.");
        Assert.AreEqual(NavigationMode.Refresh, second.Mode, "Expected the failed retry to say it was a retry.");
    }

    [TestMethod]
    public async Task A_canceled_attempt_must_be_replaced_by_a_new_one_before_the_pages_are_created()
    {
        var calls = 0;
        var server = new BuildingServer
        {
            Answer = id => ++calls == 1
                ? Task.FromCanceled<Building>(new CancellationToken(true))
                : Task.FromResult(new Building(id, "Hall"))
        };
        using var host = TestRoutes.CreateHost(server);

        var response = await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");

        Assert.IsTrue(response.Success, "Expected the page to open: a canceled attempt, for example of a page that was left, is no answer.");
        Assert.HasCount(2, server.Requests, "Expected the building to be requested again after the cancellation.");
    }

    [TestMethod]
    public async Task A_route_without_a_data_segment_must_not_wait_for_anything()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer { IsDown = true });

        var response = await host.Root.NavigateRouteAsync(this, "Login");

        Assert.IsTrue(response.Success, "Expected a page that needs no entity to open while the server is down.");
    }

    [TestMethod]
    public void A_pending_entity_must_not_leave_the_instance_of_an_earlier_one_in_the_scope()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer(), services => services.AddInheritedScopedInstance<Building>());
        var provider = host.RootScope.ServiceProvider;
        provider.SetScopedInstance(new Building("b1", "Hall"));
        var pending = new NavigationEntity<Building>("b2", _ => new TaskCompletionSource<Building>().Task);

        new Routing.Route(NavigationData.Empty.SetItem(BuildingInfo, pending)).ApplyScopedInstanceServices(provider);

        Assert.IsNull(provider.GetInstance<Building>(), "Expected the page of the second building not to get the first one while its own one loads.");
    }

    [TestMethod]
    [DataRow(false, DisplayName = "the scope had no building before")]
    [DataRow(true, DisplayName = "the application gave the scope a building before")]
    public void A_route_without_an_entity_must_leave_the_scope_as_it_was_before_the_routes(bool hasOwn)
    {
        using var host = TestRoutes.CreateHost(new BuildingServer(), services => services.AddInheritedScopedInstance<Building>());
        var provider = host.RootScope.ServiceProvider;
        var own = hasOwn ? new Building("own", "Office") : null;
        if (own is not null) provider.SetScopedInstance(own);
        var first = new Building("b1", "Hall");
        var second = new Building("b2", "Tower");
        new Routing.Route(NavigationData.Empty.SetItem(BuildingInfo, first)).ApplyScopedInstanceServices(provider);
        new Routing.Route(NavigationData.Empty.SetItem(BuildingInfo, second)).ApplyScopedInstanceServices(provider);
        Assert.AreSame(second, provider.GetInstance<Building>(), "Expected the building of the route.");

        var undo = Routing.Route.Empty.ApplyScopedInstanceServices(provider);
        var left = provider.GetInstance<Building>();
        undo();
        var putBack = provider.GetInstance<Building>();
        Routing.Route.Empty.ApplyScopedInstanceServices(provider);

        Assert.AreSame(own, left, "Expected the page without a building not to get the building of the page before it.");
        Assert.AreSame(second, putBack, "Expected the page that stays to keep its building.");
        Assert.AreSame(own, provider.GetInstance<Building>(), "Expected the next page without a building not to get it either.");
    }

    [TestMethod]
    public void A_route_without_an_entity_must_keep_what_the_application_set_after_the_route_before_it()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer(), services => services.AddInheritedScopedInstance<Building>());
        var provider = host.RootScope.ServiceProvider;
        new Routing.Route(NavigationData.Empty.SetItem(BuildingInfo, new Building("b1", "Hall"))).ApplyScopedInstanceServices(provider);
        var own = new Building("own", "Office");
        provider.SetScopedInstance(own);

        Routing.Route.Empty.ApplyScopedInstanceServices(provider);

        Assert.AreSame(own, provider.GetInstance<Building>(), "Expected only what a route has given to be taken away.");
    }

    [TestMethod]
    [DataRow(false, DisplayName = "the page is refused by its navigator")]
    [DataRow(true, DisplayName = "the page throws")]
    public async Task A_navigation_that_did_not_happen_must_keep_the_entity_of_the_scope(bool throws)
    {
        var server = new BuildingServer { Answer = _ => new TaskCompletionSource<Building>().Task };
        using var host = TestRoutes.CreateHost(server, services => services.AddInheritedScopedInstance<Building>());
        var provider = host.RootScope.ServiceProvider;
        var shown = new Building("b1", "Hall");
        provider.SetScopedInstance(shown);
        host.Plan.Intercept = (_, _) => throws
            ? throw new InvalidOperationException("The page cannot be created")
            : new NavigationResult("The page cannot be shown");

        try
        {
            await host.Root.NavigateRouteAsync(this, "Building/b2/Menu");
        }
        catch (InvalidOperationException) when (throws)
        {
        }

        Assert.AreSame(shown, provider.GetInstance<Building>(), "Expected the page that stays to keep its building.");
    }

    [TestMethod]
    public async Task A_pending_task_of_a_data_step_must_be_the_load_of_the_entity()
    {
        var server = new BuildingServer();
        using var host = TestRoutes.CreateHost(server);
        var building = host.Services.GetRequiredService<IRouteRegistry>().RootSegment[TestRoutes.Building];
        var load = new TaskCompletionSource<Building>();
        var menu = building.DataSegment!.Nested.Single(segment => segment.Name == "Menu");
        var route = Routing.Route.Empty.Add(building.DataSegment!, "b1", load.Task).Add(menu);

        var navigation = host.Root.NavigateRouteAsync(this, route).AsTask();
        load.SetResult(new Building("b1", "Hall"));
        var response = await navigation;

        Assert.IsTrue(response.Success, "Expected the page to open once the task of the caller succeeded.");
        Assert.IsEmpty(server.Requests, "Expected the task of the caller to be the load, not a request of the map.");
        Assert.IsTrue(((INavigationEntity)Layout(host).Requests[0].Route.Data[BuildingInfo]).TryGetLoadedEntity(out var loaded), "Expected the page to get the loaded building.");
        Assert.AreEqual("Hall", ((Building)loaded).Name, "Expected the building of the task of the caller.");
    }

    [TestMethod]
    [DataRow(true, DisplayName = "the new attempt is still running")]
    [DataRow(false, DisplayName = "the new attempt has loaded")]
    public async Task An_attempt_that_a_reload_replaced_must_not_fail_the_navigation(bool isPending)
    {
        var attempts = new List<TaskCompletionSource<Building>>();
        var server = new BuildingServer
        {
            Answer = _ =>
            {
                attempts.Add(new TaskCompletionSource<Building>());
                return attempts[^1].Task;
            }
        };
        using var host = TestRoutes.CreateHost(server);
        var navigation = host.Root.NavigateRouteAsync(this, "Building/b1/Menu").AsTask();
        var building = (INavigationEntity)host.Root.Requests[0].Route.Data[BuildingInfo];

        _ = building.ReloadAsync();
        if (!isPending) attempts[1].SetResult(new Building("b1", "Hall"));
        attempts[0].SetException(new HttpRequestException("The server is down"));
        if (isPending) attempts[1].SetResult(new Building("b1", "Hall"));
        var response = await navigation;

        Assert.IsTrue(response.Success, "Expected the navigation to wait for the attempt that replaced the one that failed.");
        Assert.AreEqual("Menu", Assert.ContainsSingle(Layout(host).Requests).NameSegment.Name, "Expected the page to be created with the building of the new attempt.");
    }

    [TestMethod]
    [DataRow(false, DisplayName = "the replaced attempt fails first")]
    [DataRow(true, DisplayName = "the new attempt fails first")]
    public async Task An_attempt_that_replaced_another_and_fails_must_fail_the_navigation(bool isNewFailedFirst)
    {
        var attempts = new List<TaskCompletionSource<Building>>();
        var server = new BuildingServer
        {
            Answer = _ =>
            {
                attempts.Add(new TaskCompletionSource<Building>());
                return attempts[^1].Task;
            }
        };
        using var host = TestRoutes.CreateHost(server);
        var navigation = host.Root.NavigateRouteAsync(this, "Building/b1/Menu").AsTask();
        var building = (INavigationEntity)host.Root.Requests[0].Route.Data[BuildingInfo];

        _ = building.ReloadAsync();
        if (isNewFailedFirst) attempts[1].SetException(new HttpRequestException("The second attempt failed"));
        attempts[0].SetException(new HttpRequestException("The first attempt failed"));
        if (!isNewFailedFirst) attempts[1].SetException(new HttpRequestException("The second attempt failed"));

        Assert.HasCount(2, server.Requests, "Expected no attempt that nobody asked for.");
        var response = await navigation;
        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the failure of the attempt that the page would read.");
        Assert.IsNotNull(failed.Error, "Expected the failure of the load to be reported.");
        Assert.AreEqual("The second attempt failed", failed.Error.Message, "Expected the error of the last attempt.");
    }

    [TestMethod]
    [DataRow(false, false, DisplayName = "the reload loads the building")]
    [DataRow(true, false, DisplayName = "the reload fails")]
    [DataRow(false, true, DisplayName = "the reload loads the building and the listener before the navigation throws")]
    public async Task A_reload_must_decide_a_navigation_that_waits_for_an_attempt_that_never_ends(bool isReloadFailed, bool hasListenerThatThrows)
    {
        var server = new BuildingServer { Answer = _ => new TaskCompletionSource<Building>().Task };
        using var host = TestRoutes.CreateHost(server);
        // Raised before the navigation listens to the entity, as a page that was shown before does
        if (hasListenerThatThrows)
            host.Status.EntityLoading += (_, args) => args.Entity.Changed += (_, _) => throw new InvalidOperationException("The page cannot be refreshed");
        var navigation = host.Root.NavigateRouteAsync(this, "Building/b1/Menu").AsTask();
        var building = (INavigationEntity)host.Root.Requests[0].Route.Data[BuildingInfo];
        server.Answer = id => isReloadFailed
            ? Task.FromException<Building>(new HttpRequestException("The reload failed"))
            : Task.FromResult(new Building(id, "Hall"));

        _ = building.ReloadAsync();
        var response = await navigation.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        var reported = response is NavigationFailedResponse { Error: { } error } ? error.Message : null;
        Assert.AreEqual(isReloadFailed ? "The reload failed" : null, reported, "Expected the reload to decide the navigation.");
        Assert.HasCount(isReloadFailed ? 0 : 1, Layout(host).Requests, "Expected the page below the building only when the building has loaded.");
    }

    [TestMethod]
    public async Task A_page_shown_below_the_pages_that_stay_must_share_their_entity()
    {
        var server = new BuildingServer();
        using var host = TestRoutes.CreateHost(server);
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var shown = host.Root.ActualRoute.Data[BuildingInfo];

        var response = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Building/b1/Assets"));

        Assert.IsTrue(response.Success, "Expected the page to open.");
        Assert.AreSame(shown, host.Root.ActualRoute.Data[BuildingInfo], "Expected the page to get the handle of the building page that stayed.");
        Assert.ContainsSingle(server.Requests, "Expected the building not to be loaded again.");
    }

    /// <summary>
    /// The view model of a page or a dialog that shows a building.
    /// </summary>
    private sealed class BuildingModel(INavigationData data)
    {
        public INavigationEntity Building { get; } = (INavigationEntity)data[BuildingInfo];
    }

    /// <summary>
    /// Creates a host with a building whose default page is Menu, and the dialog Edit, whose data has the name of the
    /// data of the building.
    /// </summary>
    private static NavigationTestHost CreateHostWithEditDialog(BuildingServer server, bool dialogsInHistory = true)
     => NavigationTestHost.Create(
            (views, data, routes) =>
            {
                views.Register(new ViewMap<PageView, BuildingModel>());
                data.Register<BuildingMap>();
                routes.Register((v, d) => [
                    new NameSegment(
                        "Building",
                        v[typeof(PageView)],
                        new DataSegment(BuildingInfo, d[typeof(Building)], true, new NameSegment("Menu", v[typeof(PageView)], isDefault: true))),
                    new DialogSegment("Edit", v[typeof(PageView)], new DataSegment(BuildingInfo, d[typeof(Building)]))
                ]);
            },
            services => services.AddSingleton(server),
            options => options with { DialogsInHistory = dialogsInHistory });

    [TestMethod]
    [DataRow(true, false, DisplayName = "one navigation opens both and the dialog is an entry")]
    [DataRow(false, false, DisplayName = "one navigation opens both and the history keeps no dialogs")]
    [DataRow(false, true, DisplayName = "the dialog opens over the page and the history keeps no dialogs")]
    public async Task Going_back_to_a_page_below_a_dialog_with_the_name_of_its_data_must_not_load_its_building_again(
        bool dialogsInHistory,
        bool isOpenedOverThePage
    )
    {
        var server = new BuildingServer();
        using var host = CreateHostWithEditDialog(server, dialogsInHistory);
        if (isOpenedOverThePage) await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Building/b1/Menu/!Edit/b2"));
        var building = host.Root.Route.Data[BuildingInfo];
        await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Building/b3/Menu"));
        server.IsDown = true;

        var response = await host.Root.GoAsync(this, -host.Root.Journal.CurrentIndex);

        Assert.IsTrue(response.Success, "Expected the page to be shown with the building that it had.");
        Assert.AreSame(building, host.Root.ActualRoute.Data[BuildingInfo], "Expected the page to keep the handle of its building.");
    }

    [TestMethod]
    [DataRow(false, DisplayName = "one navigation opens both")]
    [DataRow(true, DisplayName = "the dialog opens over the page")]
    public async Task Going_back_to_a_dialog_with_the_name_of_the_data_of_its_page_must_not_load_their_buildings_again(
        bool isOpenedOverThePage
    )
    {
        var server = new BuildingServer();
        using var host = CreateHostWithEditDialog(server);
        if (isOpenedOverThePage) await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Building/b1/Menu/!Edit/b2"));
        var paged = host.Root.Route.Data[BuildingInfo];
        var edited = (INavigationEntity)host.Root.ActualRoute.Data[BuildingInfo];
        await edited.LoadAsync();
        var dialogEntry = host.Root.Journal.CurrentIndex;
        await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Building/b3/Menu"));
        server.IsDown = true;

        var response = await host.Root.GoAsync(this, dialogEntry - host.Root.Journal.CurrentIndex);

        Assert.IsTrue(response.Success, "Expected the page and its dialog to be shown with the buildings that they had.");
        Assert.AreSame(paged, host.Root.Route.Data[BuildingInfo], "Expected the page to keep the handle of its building.");
        Assert.AreSame(edited, host.Root.ActualRoute.Data[BuildingInfo], "Expected the dialog to keep the handle of its building.");
    }

    [TestMethod]
    [DataRow("b1", true, DisplayName = "the dialog has the building of the page")]
    [DataRow("b2", false, DisplayName = "the dialog has another building")]
    public async Task A_dialog_that_uses_the_name_of_the_data_of_the_page_must_get_its_own_value(string dialogBuilding, bool isShared)
    {
        using var host = CreateHostWithEditDialog(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var shown = host.Root.ActualRoute.Data[BuildingInfo];

        var response = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Building/b1/Menu/!Edit/" + dialogBuilding));

        Assert.IsTrue(response.Success, "Expected the dialog to open.");
        var edited = Assert.IsInstanceOfType<INavigationEntity>(host.Root.ActualRoute.Data[BuildingInfo], "Expected the handle of the building of the dialog.");
        Assert.AreEqual(dialogBuilding, edited.Primitive, "Expected the building that the route gives the dialog.");
        Assert.AreEqual(isShared, ReferenceEquals(shown, edited), "Expected the handle of the page only for the same building.");
    }

    [TestMethod]
    [DataRow(false, DisplayName = "the page of the building has no view model")]
    [DataRow(true, DisplayName = "the view model of the page of the building takes the handle")]
    public async Task A_page_and_a_dialog_that_use_one_name_in_one_navigation_must_each_get_their_own_value(bool hasViewModel)
    {
        var server = new BuildingServer();
        using var host = CreateHostWithEditDialog(server);
        if (hasViewModel)
        {
            host.Plan.Intercept = (navigator, request) => request is PrimitiveDataSegmentNavigationRequest
                ? navigator.Region.Scope.CreateViewModel(request, request.Route.Data)
                : null;
        }

        var response = await host.Root.NavigateRouteAsync(this, "Building/b1/Menu/!Edit/b2");

        Assert.IsTrue(response.Success, "Expected the dialog to open.");
        Assert.AreEqual("b1", ((INavigationEntity)host.Root.Route.Data[BuildingInfo]).Primitive, "Expected the page of the building to keep its building.");
        var menu = Assert.ContainsSingle(Layout(host).Requests, "Expected the menu to be shown.");
        Assert.AreEqual("b1", ((INavigationEntity)menu.Route.Data[BuildingInfo]).Primitive, "Expected the menu to get the building of its page.");
        var dialog = Assert.IsInstanceOfType<BuildingModel>(((FakeDialogNavigator)host.Root.LeafNavigator).ViewModel, "Expected the view model of the dialog.");
        Assert.AreEqual("b2", dialog.Building.Primitive, "Expected the dialog to get the building that the route gives it.");
        Assert.AreEqual("b1", server.Requests[0], "Expected the menu to wait for the building of its page.");
    }

    [TestMethod]
    public async Task A_retry_of_a_page_before_a_dialog_with_the_name_of_its_data_must_give_the_page_its_own_building()
    {
        var server = new BuildingServer { IsDown = true };
        using var host = CreateHostWithEditDialog(server);
        var failed = (NavigationFailedResponse)await host.Root.NavigateRouteAsync(this, "Building/b1/Menu/!Edit/b2");
        server.IsDown = false;

        var response = await failed.Retry!();

        Assert.IsTrue(response.Success, "Expected the retry to open the menu and the dialog.");
        var menu = Assert.ContainsSingle(Layout(host).Requests, "Expected the menu to be shown.");
        Assert.AreEqual("b1", ((INavigationEntity)menu.Route.Data[BuildingInfo]).Primitive, "Expected the menu to get the building of the page that stayed.");
        Assert.IsTrue(((INavigationEntity)host.Root.Route.Data[BuildingInfo]).IsLoaded, "Expected the building that failed to be loaded again before the menu.");
        Assert.AreEqual("b2", ((INavigationEntity)host.Root.ActualRoute.Data[BuildingInfo]).Primitive, "Expected the dialog to get the building that the route gives it.");
    }

    /// <summary>
    /// Creates a host with the page Login and its dialog Edit of a building, which has the page Name after the building.
    /// </summary>
    private static NavigationTestHost CreateHostWithDialogOfBuilding(BuildingServer server)
     => NavigationTestHost.Create(
            (views, data, routes) =>
            {
                views.Register(new ViewMap<PageView>());
                data.Register<BuildingMap>();
                routes.Register((v, d) => [
                    new NameSegment(
                        "Login",
                        v[typeof(PageView)],
                        nested: [
                            new DialogSegment("Edit", v[typeof(PageView)], new DataSegment(BuildingInfo, d[typeof(Building)], true, new NameSegment("Name", v[typeof(PageView)])))
                        ])
                ]);
            },
            services => services.AddSingleton(server));

    [TestMethod]
    public async Task Closing_a_dialog_whose_page_waits_for_an_entity_must_end_the_navigation_that_opened_it()
    {
        var server = new BuildingServer { Answer = _ => new TaskCompletionSource<Building>().Task };
        using var host = CreateHostWithDialogOfBuilding(server);
        await host.Root.NavigateRouteAsync(this, "Login");
        var navigation = host.Root.NavigateRouteAsync(this, "Login/!Edit/b1/Name").AsTask();
        var dialog = host.Plan.Alive.OfType<FakeDialogNavigator>().Single(open => open.IsOpen);

        dialog.CloseByUser();
        var response = await navigation.WaitAsync(TimeSpan.FromSeconds(5), TestContext.CancellationToken);

        Assert.IsInstanceOfType<NavigationSuccessfulResponse>(response, "Expected the page below the dialog, as the user closed the dialog before its page was shown.");
        Assert.AreEqual("Login", host.Root.ActualRoute.ToPath(), "Expected the page below the dialog.");
        Assert.IsFalse(host.Plan.Navigated.Any(shown => shown.Request.NameSegment.Name == "Name"), "Expected no page inside the dialog that was closed.");
    }

    private static NavigationTestHost CreateShellHost()
     => NavigationTestHost.Create(
            (views, data, routes) =>
            {
                views.Register(new ViewMap<PageView>());
                data.Register<BuildingMap>();
                routes.Register((v, d) => [
                    new NameSegment("Shell", v[typeof(PageView)], nested: [
                        new NameSegment("Building", v[typeof(PageView)], new DataSegment(BuildingInfo, d[typeof(Building)], true, new NameSegment("Menu", v[typeof(PageView)]))),
                        new NameSegment("Other", v[typeof(PageView)])
                    ])
                ]);
            },
            services => { services.AddSingleton(new BuildingServer()); services.AddInheritedScopedInstance<Building>(); });

    [TestMethod]
    public async Task A_dialog_below_a_data_segment_that_is_requested_through_the_region_of_its_page_must_wait_until_the_entity_is_loaded()
    {
        var answer = new TaskCompletionSource<Building>();
        using var host = TestRoutes.CreateHost(new BuildingServer { Answer = _ => answer.Task });
        var page = host.Root.NavigateRouteAsync(this, "Building/b1/Menu").AsTask();

        var dialog = host.Root.NavigateRouteAsync(this, "!AddAsset").AsTask();
        var isOpen = host.Plan.Alive.OfType<FakeDialogNavigator>().Any(d => d.IsOpen);
        answer.SetResult(new Building("b1", "Hall"));
        await Task.WhenAll(page, dialog);

        Assert.IsFalse(isOpen, "Expected the dialog of the building to wait for the building.");
    }

    [TestMethod]
    public async Task A_dialog_that_is_opened_while_the_entity_of_its_page_loads_must_stay_open_when_the_page_below_is_shown()
    {
        var answer = new TaskCompletionSource<Building>();
        using var host = TestRoutes.CreateHost(new BuildingServer { Answer = _ => answer.Task });
        var page = host.Root.NavigateRouteAsync(this, "Building/b1/Menu").AsTask();
        var dialog = host.Root.NavigateRouteAsync(this, "!AddAsset").AsTask();

        answer.SetResult(new Building("b1", "Hall"));
        await Task.WhenAll(page, dialog);

        Assert.IsTrue(host.Plan.Alive.OfType<FakeDialogNavigator>().Any(d => d.IsOpen), "Expected the dialog that the user opened to stay.");
    }

    [TestMethod]
    public async Task A_page_without_an_entity_in_a_shell_must_not_get_the_entity_of_the_page_before_it()
    {
        using var host = CreateShellHost();
        await host.Root.NavigateRouteAsync(this, "Shell/Building/b1/Menu");
        var shell = host.Root.ChildNavigator!;

        await shell.NavigateRouteAsync(this, "Other");

        Assert.IsNull(shell.ServiceProvider.GetInstance<Building>(), "Expected the page without a building not to get the building of the page before it.");
    }

    [TestMethod]
    public async Task A_region_that_is_emptied_must_not_keep_the_entity_of_its_page()
    {
        using var host = CreateShellHost();
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, "Shell");
        var shell = host.Root.ChildNavigator!;
        await shell.NavigateLocalSegmentAsync(this, "Building", new Building("b1", "Hall"));

        await host.Root.GoBackAsync(this);

        Assert.AreEqual("Shell", host.Root.ActualRoute.ToPath(), "Expected the region of the shell to be empty.");
        Assert.IsNull(shell.ServiceProvider.GetInstance<Building>(), "Expected what the route gave to be taken away with the route.");
    }
}
