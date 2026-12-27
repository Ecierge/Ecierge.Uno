namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Routing;
using Ecierge.Uno.Navigation.Tests.Doubles;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;

/// <summary>
/// Opening the page that a link names: the common part of what is shown stays, the rules still decide, and a link that
/// names no page fails with the reason.
/// </summary>
[TestClass, UnitTestCategory, NavigationTestCategory]
public class DeepLinkNavigationTests
{
    private static NavigationTestHost CreateHost(Action<IServiceCollection>? configureServices = null)
     => TestRoutes.CreateHost(new BuildingServer(), configureServices, options => options with { DeepLinkScheme = "ecierge-console" });

    [TestMethod]
    public async Task A_link_must_open_the_page_below_the_shell_that_is_shown()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var layout = (FakeNavigator)host.Root.ChildNavigator!;

        var response = await layout.NavigateToLinkAsync(this, new Uri("ecierge-console://Building/b1/Assets"));

        Assert.IsTrue(response.Success, "Expected the page to open.");
        Assert.ContainsSingle(host.Root.Requests, "Expected the building page, which is right, to stay.");
        Assert.AreSequenceEqual(new[] { "Menu", "Assets" }, layout.Requests.Select(r => r.NameSegment.Name), "Expected only the page below the building to change.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Menu", "Building/b1/Assets" }, host.Root.Journal.Entries.Select(e => e.Path), "Expected the link to be a step of the history.");
    }

    [TestMethod]
    public async Task A_link_must_keep_the_handles_of_the_pages_that_stay()
    {
        var server = new BuildingServer();
        using var host = TestRoutes.CreateHost(server, null, options => options with { DeepLinkScheme = "ecierge-console" });
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var held = host.Root.ActualRoute.Data[TestRoutes.BuildingData];

        await host.Root.NavigateToLinkAsync(this, new Uri("ecierge-console://Building/b1/Assets"));

        Assert.AreSame(held, host.Root.ActualRoute.Data[TestRoutes.BuildingData], "Expected the page of the link to share the handle of the building.");
        Assert.AreSequenceEqual(new[] { "b1" }, server.Requests, "Expected the building not to be loaded again.");
    }

    private sealed class LaunchedWith(Uri launch) : IDeepLinkSource
    {
        public Uri? LaunchUri => launch;

        public event EventHandler<Uri>? Received
        {
            add { }
            remove { }
        }
    }

    [TestMethod]
    public void The_link_that_started_the_application_must_wait_once_whatever_the_number_of_windows()
    {
        var source = new LaunchedWith(new Uri("ecierge-console://Building/b1/Menu"));
        using var host = CreateHost(services => services.AddSingleton<IDeepLinkSource>(source));
        var pending = host.Services.GetRequiredService<IPendingNavigation>();
        WindowIntegration.Attach(host.Root);
        Assert.AreEqual("Building/b1/Menu", pending.Consume(), "Expected the first window to find the link.");

        WindowIntegration.Attach(host.Root);

        Assert.IsNull(pending.Path, "Expected the second window to open its first page.");
    }

    [TestMethod]
    public void A_launch_link_of_blanks_must_leave_the_first_page_to_the_window()
    {
        var source = new LaunchedWith(new Uri("ecierge-console:/%20"));
        using var host = CreateHost(services => services.AddSingleton<IDeepLinkSource>(source));
        var pending = host.Services.GetRequiredService<IPendingNavigation>();

        WindowIntegration.Attach(host.Root);

        Assert.IsNull(pending.Path, "Expected the window to start with its default page instead of failing.");
    }

    /// <summary>
    /// Hands links to an application that runs.
    /// </summary>
    private sealed class RunningSource : IDeepLinkSource
    {
        public Uri? LaunchUri => null;

        public event EventHandler<Uri>? Received;

        public bool IsListenedTo => Received is not null;

        public void Receive(string link) => Received?.Invoke(this, new Uri(link));
    }

    private static FakeNavigator OpenAnotherWindow(NavigationTestHost host)
     => (FakeNavigator)NavigationScope.CreateRoot(
            host.Services.CreateScope(),
            host.Services.GetRequiredService<ImmediateDispatcher>(),
            host.Services.GetRequiredService<IRouteRegistry>().RootSegment,
            typeof(FakeNavigator)
        ).Region.Navigator;

    [TestMethod]
    public void A_link_that_reaches_two_windows_must_be_opened_by_the_first()
    {
        var source = new RunningSource();
        using var host = CreateHost(services => services.AddSingleton<IDeepLinkSource>(source));
        var second = OpenAnotherWindow(host);
        WindowIntegration.Attach(host.Root);
        WindowIntegration.Attach(second);

        source.Receive("ecierge-console://Building/b1/Assets");

        Assert.AreEqual("Building/b1/Assets", host.Root.Journal.Current?.Path, "Expected the window that was connected first to open the page.");
        Assert.IsEmpty(second.Requests, "Expected the other window to keep what it shows.");
    }

    [TestMethod]
    public void A_link_that_reaches_the_application_on_another_thread_must_be_opened_on_the_thread_of_the_window()
    {
        var source = new RunningSource();
        var dispatcher = new ImmediateDispatcher();
        var rulesOnThread = new List<bool>();
        using var host = CreateHost(services =>
        {
            services.RemoveAll<ImmediateDispatcher>();
            services.AddSingleton(dispatcher);
            services.AddSingleton<IDeepLinkSource>(source);
            services.RemoveAll<IAuthorizationService>();
            services.AddSingleton<IAuthorizationService>(new PredicateAuthorizationService(_ =>
            {
                rulesOnThread.Add(dispatcher.HasThreadAccess);
                return true;
            }));
        });
        WindowIntegration.Attach(host.Root);
        dispatcher.HasThreadAccess = false;

        source.Receive("ecierge-console://Building/b1/Assets");

        Assert.AreEqual("Building/b1/Assets", host.Root.Journal.Current!.Path, "Expected the page of the link to open.");
        Assert.IsNotEmpty(rulesOnThread, "Expected the rules to be asked about the page.");
        Assert.DoesNotContain(false, rulesOnThread, "Expected the whole navigation of the link to run on the thread of the window, as the controls of the pages are used there.");
    }

    [TestMethod]
    public async Task A_link_that_reaches_the_application_must_add_an_entry_to_the_history()
    {
        var source = new RunningSource();
        using var host = CreateHost(services => services.AddSingleton<IDeepLinkSource>(source));
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        WindowIntegration.Attach(host.Root);

        source.Receive("ecierge-console://Building/b1/Assets");

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu", "Building/b1/Assets" }, host.Root.Journal.Entries.Select(e => e.Path), "Expected the link to add an entry, because the user works and may want to go back.");
        Assert.IsTrue(host.Root.Journal.CanGoBack, "Expected the user to be able to return to the page that the link left.");
    }

    [TestMethod]
    public async Task A_link_that_cannot_be_opened_must_leave_the_page_that_is_shown()
    {
        var source = new RunningSource();
        using var host = CreateHost(services => services.AddSingleton<IDeepLinkSource>(source));
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        WindowIntegration.Attach(host.Root);

        source.Receive("ecierge-console://Nope/x");

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu" }, host.Root.Journal.Entries.Select(e => e.Path), "Expected the page to stay: the default page opens only for the link that started the application.");
    }

    [TestMethod]
    public void The_next_window_must_open_a_link_after_the_first_is_closed()
    {
        var source = new RunningSource();
        using var host = CreateHost();
        var second = OpenAnotherWindow(host);
        var receiver = new DeepLinkReceiver(source, NullLogger.Instance);
        var closeFirst = receiver.Connect(host.Root, 1);
        var closeSecond = receiver.Connect(second, 2);

        closeFirst();
        source.Receive("ecierge-console://Building/b1/Assets");

        Assert.IsEmpty(host.Root.Requests, "Expected a window that is closed to open nothing.");
        Assert.AreEqual("Building/b1/Assets", second.Journal.Current?.Path, "Expected the window that is left to open the page.");

        closeSecond();

        Assert.IsFalse(source.IsListenedTo, "Expected the source not to keep the windows that are closed.");
    }

    [TestMethod]
    public void A_window_that_gets_another_root_navigator_must_keep_its_place()
    {
        var source = new RunningSource();
        using var host = CreateHost();
        var second = OpenAnotherWindow(host);
        var replacement = OpenAnotherWindow(host);
        var receiver = new DeepLinkReceiver(source, NullLogger.Instance);
        var disconnect = receiver.Connect(host.Root, 1);
        receiver.Connect(second, 2);

        disconnect();
        receiver.Connect(replacement, 1);
        source.Receive("ecierge-console://Building/b1/Assets");

        Assert.AreEqual("Building/b1/Assets", replacement.Journal.Current?.Path, "Expected the first window to stay the first after it was initialized again.");
        Assert.IsEmpty(second.Requests, "Expected the other window to keep what it shows.");
    }

    private sealed class LastWindows(int count) : IDeepLinkTargetSelector
    {
        public IEnumerable<Navigator> Select(Uri link, IReadOnlyList<Navigator> roots) => roots.TakeLast(count);
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    public void The_selector_of_the_application_must_choose_the_windows_that_open_a_link(int count)
    {
        var source = new RunningSource();
        using var host = CreateHost(services => services
            .AddSingleton<IDeepLinkSource>(source)
            .AddSingleton<IDeepLinkTargetSelector>(new LastWindows(count)));
        var second = OpenAnotherWindow(host);
        WindowIntegration.Attach(host.Root);
        WindowIntegration.Attach(second);

        source.Receive("ecierge-console://Building/b1/Assets");

        Assert.AreEqual(count > 0, second.Requests.Count > 0, "Expected the last window to open the page when the selector gives one.");
        Assert.AreEqual(count > 1, host.Root.Requests.Count > 0, "Expected the first window to open the page only when the selector gives both.");
    }

    [TestMethod]
    public async Task A_page_of_a_launch_link_that_cannot_be_created_must_give_way_to_the_default_page()
    {
        using var host = NavigationTestHost.Create((views, _, routes) =>
        {
            views.Register(new ViewMap<PageView>());
            routes.Register((v, _) => [
                new NameSegment("Home", v[typeof(PageView)], isDefault: true),
                new NameSegment("Broken", v[typeof(PageView)])
            ]);
        });
        host.Plan.Hold = (_, request) => request.NameSegment.Name == "Broken"
            ? Task.FromException(new InvalidOperationException("The view cannot be created"))
            : null;
        host.Services.GetRequiredService<IPendingNavigation>().Set("Broken");

        await WindowExtensions.OpenFirstPageAsync(host.Root, host.Services.GetRequiredService<IRouteRegistry>().RootSegment, this);

        Assert.AreEqual("Home", host.Root.Journal.Current?.Path, "Expected the application to show a page whatever the link names.");
    }

    [TestMethod]
    public async Task A_link_must_open_the_first_page_of_a_window_that_shows_nothing()
    {
        using var host = CreateHost();

        var response = await host.Root.NavigateToLinkAsync(this, new Uri("https://console.example.com/Building/b1/Details/Floors"));

        Assert.IsTrue(response.Success, "Expected the page to open from nothing.");
        Assert.AreEqual("Building/b1/Details/Floors", host.Root.Journal.Current!.Path, "Expected the whole route of the link to be shown.");
    }

    [TestMethod]
    public async Task A_link_may_replace_the_current_entry_of_the_history()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Login");

        await host.Root.NavigateToLinkAsync(this, new Uri("ecierge-console://Building/b1/Menu"), HistoryMode.Replace);

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu" }, host.Root.Journal.Entries.Select(e => e.Path), "Expected the page of the link to take the place of the login.");
    }

    [TestMethod]
    public async Task A_link_that_is_not_of_the_application_must_fail_with_the_reason()
    {
        using var host = CreateHost();

        var response = await host.Root.NavigateToLinkAsync(this, new Uri("com.example.auth://callback/code"));

        var failed = response as NavigationFailedResponse;
        Assert.IsNotNull(failed, "Expected a failure.");
        Assert.ContainsSingle(failed.Errors, "Expected the reason to be told.");
        Assert.IsEmpty(host.Root.Requests, "Expected no navigation.");
    }

    [TestMethod]
    public async Task A_link_to_a_page_that_does_not_exist_must_fail_with_the_exception()
    {
        using var host = CreateHost();

        var response = await host.Root.NavigateToLinkAsync(this, new Uri("ecierge-console://Nope/x"));

        var failed = response as NavigationFailedResponse;
        Assert.IsNotNull(failed, "Expected a failure.");
        Assert.IsInstanceOfType<NestedSegmentNotFoundException>(failed.Error, "Expected the exception of the segment that was not found.");
        Assert.IsEmpty(host.Root.Requests, "Expected no navigation.");
    }

    [TestMethod]
    public async Task A_link_must_be_checked_by_the_rules_like_any_other_navigation()
    {
        using var host = CreateHost(services =>
        {
            services.RemoveAll<IAuthorizationService>();
            services.AddSingleton<IAuthorizationService>(new PredicateAuthorizationService(_ => false, "Sign in first"));
        });

        var response = await host.Root.NavigateToLinkAsync(this, new Uri("ecierge-console://Building/b1/Assets"));

        var denied = response as NavigationDeniedResponse;
        Assert.IsNotNull(denied, "Expected the rules to refuse the page of the link.");
        Assert.AreSequenceEqual(new[] { "Sign in first" }, denied.Reasons, "Expected the reason, so that the application can send the user to sign in.");
    }

    [TestMethod]
    public async Task A_link_with_a_separator_inside_a_value_must_open_the_page_of_that_value()
    {
        var server = new BuildingServer();
        using var host = TestRoutes.CreateHost(server, null, options => options with { DeepLinkScheme = "ecierge-console" });

        var response = await host.Root.NavigateToLinkAsync(this, new Uri("ecierge-console://Building/a%2Fb/Menu"));

        Assert.IsTrue(response.Success, "Expected the page to open.");
        Assert.AreSequenceEqual(new[] { "a/b" }, server.Requests, "Expected the value to be read as one, with its separator.");
        Assert.AreEqual("Building/a%2Fb/Menu", host.Root.Journal.Current!.Path, "Expected the history to write the value as a route does.");
    }

    [TestMethod]
    [DataRow("ecierge-console://Building/%21private/Menu", "!private")]
    [DataRow("https://console.example.com/Building/%21private/Menu", "!private")]
    [DataRow("ecierge-console://Building/%21/Menu", "!")]
    public async Task A_link_to_a_value_that_starts_with_an_exclamation_mark_must_open_the_page_of_that_value(string link, string value)
    {
        var server = new BuildingServer();
        using var host = TestRoutes.CreateHost(server, null, options => options with { DeepLinkScheme = "ecierge-console" });

        var response = await host.Root.NavigateToLinkAsync(this, new Uri(link));

        Assert.IsTrue(response.Success, "Expected the page of the building to open.");
        Assert.AreSequenceEqual(new[] { value }, server.Requests, "Expected the escaped mark to be a part of the value and not the qualifier of a dialog.");
    }

    [TestMethod]
    public async Task A_link_to_a_dialog_must_open_the_dialog_over_its_page()
    {
        using var host = CreateHost();

        var response = await host.Root.NavigateToLinkAsync(this, new Uri("ecierge-console://Building/b1/Menu/!AddAsset"));

        Assert.IsTrue(response.Success, "Expected the page and the dialog to open.");
        Assert.IsInstanceOfType<FakeDialogNavigator>(host.Root.LeafNavigator, "Expected the dialog to be the innermost region.");
    }

    [TestMethod]
    public async Task A_link_to_a_dialog_that_has_no_view_must_fail_with_the_exception()
    {
        using var host = NavigationTestHost.Create(
            (_, _, routes) => routes.Register((_, _) => [new DialogSegment("Broken")]),
            configureOptions: options => options with { DeepLinkScheme = "ecierge-console" });

        var response = await host.Root.NavigateToLinkAsync(this, new Uri("ecierge-console:!Broken"));

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected a failure, as for a page that has no view.");
        Assert.IsInstanceOfType<InvalidOperationException>(failed.Error, "Expected the mistake in the registration not to be taken for a wrong link.");
    }

    [TestMethod]
    public async Task A_link_to_a_page_whose_view_cannot_be_created_must_fail_with_the_exception()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Login");
        var error = new InvalidOperationException("The view cannot be created");
        host.Plan.Hold = (_, request) => request.NameSegment.Name == "Menu" ? Task.FromException(error) : null;

        var response = await host.Root.NavigateToLinkAsync(this, new Uri("ecierge-console://Building/b1/Menu"));

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected a failure, so that whoever opens a link needs no handler of exceptions besides it.");
        Assert.AreSame(error, failed.Error, "Expected the exception of the view.");
        Assert.AreEqual(error.Message, Assert.ContainsSingle(failed.Errors), "Expected the reason to be told.");
        Assert.AreEqual("Building/b1", failed.Route.ToPath(), "Expected the route up to the page that failed.");
        Assert.AreSequenceEqual(new[] { "Login", "Building/b1" }, host.Root.Journal.Entries.Select(e => e.Path), "Expected the history to have the page that is shown, and not the one that failed.");
    }

    [TestMethod]
    public async Task A_link_to_a_value_whose_data_map_cannot_be_created_must_fail_with_the_exception()
    {
        var error = new InvalidOperationException("The data map cannot be created");
        using var host = CreateHost(services =>
        {
            services.RemoveAll<BuildingMap>();
            services.AddSingleton<BuildingMap>(_ => throw error);
        });

        var response = await host.Root.NavigateToLinkAsync(this, new Uri("ecierge-console://Building/b1/Menu"));

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected a failure.");
        Assert.AreSame(error, failed.Error, "Expected the exception of the data map.");
        Assert.IsEmpty(host.Root.Requests, "Expected no navigation.");
    }

    [TestMethod]
    public async Task A_missing_argument_must_be_refused()
    {
        using var host = CreateHost();

        await Assert.ThrowsExactlyAsync<ArgumentNullException>(async () => await host.Root.NavigateToLinkAsync(this, null!), "Expected a missing link to be refused.");
    }

    /// <summary>
    /// Creates a host with a building that has the pages Menu and Assets, and the dialog that edits a building.
    /// </summary>
    private static NavigationTestHost CreateBuildingDialogHost(BuildingServer server, Action<IServiceCollection>? configureServices = null)
     => NavigationTestHost.Create(
            (views, data, routes) =>
            {
                views.Register(new ViewMap<PageView>());
                data.Register<BuildingMap>();
                routes.Register((v, d) => [
                    new NameSegment(
                        TestRoutes.Building,
                        v[typeof(PageView)],
                        new DataSegment(
                            TestRoutes.BuildingData,
                            d[typeof(Building)],
                            true,
                            new NameSegment("Menu", v[typeof(PageView)]),
                            new NameSegment("Assets", v[typeof(PageView)]))),
                    new DialogSegment("EditBuilding", v[typeof(PageView)], new DataSegment(TestRoutes.BuildingData, d[typeof(Building)]))
                ]);
            },
            services =>
            {
                services.AddSingleton(server);
                configureServices?.Invoke(services);
            },
            options => options with { DeepLinkScheme = "ecierge-console" });

    [TestMethod]
    public async Task A_link_from_a_dialog_of_another_building_must_ask_the_rules_about_the_building_of_the_page_that_stays()
    {
        var server = new BuildingServer();
        // The user may see the pages of the building b1 only, and may open the dialog of any building
        using var host = CreateBuildingDialogHost(server, services =>
        {
            services.RemoveAll<IAuthorizationService>();
            services.AddSingleton<IAuthorizationService>(new PredicateAuthorizationService(route =>
                route.Segments.Any(step => step.IsDialog)
                || route.Data[TestRoutes.BuildingData] is INavigationEntity { Primitive: "b1" }
            ));
        });
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu/!EditBuilding/b2");
        var held = host.Root.Route.Data[TestRoutes.BuildingData];

        var response = await host.Root.NavigateToLinkAsync(this, new Uri("ecierge-console://Building/b1/Assets"));

        Assert.IsTrue(response.Success, "Expected the rules to be asked about the building of the page that stays, not about the one of the dialog.");
        Assert.AreEqual("Building/b1/Assets", host.Root.ActualRoute.ToPath(), "Expected the page of the link to take the place of the dialog and of the page below it.");
        Assert.AreSame(held, host.Root.ActualRoute.Data[TestRoutes.BuildingData], "Expected the page of the link to share the handle of the building.");
    }

    [TestMethod]
    public async Task A_link_to_a_dialog_of_another_value_must_ask_the_rules_about_that_value()
    {
        var asked = new List<object>();
        using var host = NavigationTestHost.Create(
            (views, _, routes) =>
            {
                views.Register(new ViewMap<PageView>());
                routes.Register((v, _) => [
                    new NameSegment("Item", v[typeof(PageView)], new DataSegment("ItemId", null, true, new NameSegment("Menu", v[typeof(PageView)]))),
                    new DialogSegment("Edit", v[typeof(PageView)], new DataSegment("ItemId", null))
                ]);
            },
            services =>
            {
                services.RemoveAll<IAuthorizationService>();
                services.AddSingleton<IAuthorizationService>(new PredicateAuthorizationService(route =>
                {
                    asked.Add(route.Data["ItemId"]);
                    return true;
                }));
            },
            options => options with { DeepLinkScheme = "ecierge-console" });
        await host.Root.NavigateRouteAsync(this, "Item/a/Menu/!Edit/c");
        asked.Clear();

        var response = await host.Root.NavigateToLinkAsync(this, new Uri("ecierge-console://Item/a/Menu/!Edit/b"));

        Assert.IsTrue(response.Success, "Expected the dialog of the link to open.");
        Assert.AreSequenceEqual(new object[] { "b" }, asked.Distinct(), "Expected the rules to be asked about the value of the dialog of the link only.");
    }

    /// <summary>A room is loaded with the hall that the data of its route names, if it names one.</summary>
    private sealed record Room(string? HallId, string Number);

    private sealed class RoomMap : NavigationDataMap<Room>
    {
        public override Task<Room> LoadEntityAsync(string primitive) => Task.FromResult(new Room(null, primitive));

        public override Task<Room> LoadEntityAsync(string primitive, INavigationData data)
         => Task.FromResult(new Room(data.TryGetValue("HallInfo", out var hall) ? ((INavigationEntity)hall).Primitive : null, primitive));

        protected override string ToPrimitive(Room entity) => entity.Number;
    }

    [TestMethod]
    public async Task A_link_to_a_dialog_must_give_its_loader_the_hall_of_the_page_that_the_link_names()
    {
        static async Task<bool> IsInHallAsync(Routing.Route route)
         => (await ((NavigationEntity<Room>)route.Data["RoomInfo"]).GetAsync()).HallId == "h1";

        // A building has rooms, whose tables stand in halls, and halls of its own; the dialog edits a room
        using var host = NavigationTestHost.Create(
            (views, data, routes) =>
            {
                views.Register(new ViewMap<PageView>());
                data.Register<BuildingMap>();
                data.Register<RoomMap>();
                routes.Register((v, d) => [
                    new NameSegment(
                        TestRoutes.Building,
                        v[typeof(PageView)],
                        new DataSegment(
                            TestRoutes.BuildingData,
                            d[typeof(Building)],
                            true,
                            new NameSegment(
                                "Room",
                                v[typeof(PageView)],
                                new DataSegment(
                                    "RoomInfo",
                                    d[typeof(Room)],
                                    true,
                                    new NameSegment("Table", v[typeof(PageView)], new DataSegment("HallInfo", d[typeof(Building)])))),
                            new NameSegment("Hall", v[typeof(PageView)], new DataSegment("HallInfo", d[typeof(Building)])))),
                    new DialogSegment("EditRoom", v[typeof(PageView)], new DataSegment("RoomInfo", d[typeof(Room)]))
                ]);
            },
            services =>
            {
                services.AddSingleton(new BuildingServer());
                services.RemoveAll<IAuthorizationService>();
                // The user may edit the rooms of the hall h1 only
                services.AddSingleton<IAuthorizationService>(new GatedAuthorizationService(
                    route => route.Segments.Any(step => step.IsDialog) ? IsInHallAsync(route) : null
                ));
            },
            options => options with { DeepLinkScheme = "ecierge-console" });
        var shown = await host.Root.NavigateRouteAsync(this, "Building/b1/Hall/h1/!EditRoom/r1");
        Assert.IsTrue(shown.Success, "Expected the dialog of a room of the hall to open.");

        var response = await host.Root.NavigateToLinkAsync(this, new Uri("ecierge-console://Building/b1/Hall/h1/!EditRoom/r2"));

        Assert.IsTrue(response.Success, "Expected the rules to be asked with a room that knows the hall of the link.");
        Assert.AreEqual("Building/b1/Hall/h1/!EditRoom/r2", host.Root.ActualRoute.ToPath(), "Expected the dialog of the link to take the place of the one that was open.");
    }

    [TestMethod]
    public async Task A_link_to_a_dialog_of_the_entity_of_a_page_that_stays_must_share_its_handle()
    {
        var server = new BuildingServer();
        using var host = CreateBuildingDialogHost(server);
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var held = (INavigationEntity)host.Root.ActualRoute.Data[TestRoutes.BuildingData];
        await held.LoadTask;

        var response = await host.Root.NavigateToLinkAsync(this, new Uri("ecierge-console://Building/b1/Menu/!EditBuilding/b1"));

        Assert.IsTrue(response.Success, "Expected the dialog to open.");
        Assert.IsInstanceOfType<FakeDialogNavigator>(host.Root.LeafNavigator, "Expected the dialog to be the innermost region.");
        Assert.AreSame(held, host.Root.LeafNavigator.Route.Data[TestRoutes.BuildingData], "Expected the dialog to share the handle of the page.");
        Assert.AreSequenceEqual(new[] { "b1" }, server.Requests, "Expected the building not to be loaded again.");
    }

    /// <summary>
    /// Creates a host with the routes of a start from a link: the default page Home with the page Reports inside it, the
    /// page Second, a building with the page Menu, and the dialog Wizard with the page Step inside it.
    /// </summary>
    private static NavigationTestHost CreateLaunchHost(Action<IServiceCollection>? configureServices = null)
     => NavigationTestHost.Create(
            (views, data, routes) =>
            {
                views.Register(new ViewMap<PageView>());
                data.Register<BuildingMap>();
                routes.Register((v, d) => [
                    new NameSegment("Home", v[typeof(PageView)], isDefault: true, nested: [new NameSegment("Reports", v[typeof(PageView)])]),
                    new NameSegment("Second", v[typeof(PageView)]),
                    new NameSegment(
                        TestRoutes.Building,
                        v[typeof(PageView)],
                        new DataSegment(TestRoutes.BuildingData, d[typeof(Building)], true, new NameSegment("Menu", v[typeof(PageView)]))),
                    new DialogSegment("Wizard", v[typeof(PageView)], nested: [new NameSegment("Step", v[typeof(PageView)])])
                ]);
            },
            services =>
            {
                services.AddSingleton(new BuildingServer());
                configureServices?.Invoke(services);
            });

    private async Task StartWithAsync(NavigationTestHost host, string path)
    {
        host.Services.GetRequiredService<IPendingNavigation>().Set(path);
        await WindowExtensions.OpenFirstPageAsync(host.Root, host.Services.GetRequiredService<IRouteRegistry>().RootSegment, this);
    }

    [TestMethod]
    public async Task A_launch_link_that_opens_must_replace_the_first_entry_and_be_the_only_page()
    {
        using var host = CreateLaunchHost();
        host.Root.Journal.Record(host.Root.ParseRoute("Second"), HistoryMode.Push);

        await StartWithAsync(host, "Building/b1/Menu");

        Assert.AreEqual("Building/b1/Menu", host.Root.ActualRoute.ToPath(), "Expected the page of the link to be shown and not the default page.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Menu" }, host.Root.Journal.Entries.Select(e => e.Path), "Expected the page of the link to take the place of the first entry.");
    }

    [TestMethod]
    [DataRow("Nope/x", DisplayName = "no such page")]
    [DataRow("Second", DisplayName = "the rules refuse the page")]
    public async Task A_launch_link_that_opens_no_page_must_be_logged(string path)
    {
        var logs = new FakeLoggerProvider();
        using var host = CreateLaunchHost(services =>
        {
            services.AddSingleton<ILoggerProvider>(logs);
            services.RemoveAll<IAuthorizationService>();
            services.AddSingleton<IAuthorizationService>(new PredicateAuthorizationService(route => route.ToPath() != "Second", "Sign in first"));
        });

        await StartWithAsync(host, path);

        var record = Assert.ContainsSingle(logs.Collector.GetSnapshot().Where(entry => entry.Message.Contains(path, StringComparison.Ordinal)), "Expected the link to be named in the log once.");
        Assert.AreEqual(LogLevel.Warning, record.Level, "Expected a warning, as for a link that reaches the running application.");
        Assert.AreEqual("Home", host.Root.ActualRoute.ToPath(), "Expected the default page in the place of the page of the link.");
    }

    [TestMethod]
    public async Task A_launch_link_that_names_only_a_dialog_must_not_start_the_application_empty()
    {
        using var host = CreateLaunchHost();

        await StartWithAsync(host, "!Wizard/Step");

        Assert.AreEqual("Home", host.Root.Route.ToPath(), "Expected the default page under the dialog.");
        Assert.AreEqual("Home/!Wizard/Step", host.Root.ActualRoute.ToPath(), "Expected the dialog of the link over the default page.");
        Assert.AreSequenceEqual(new[] { "Home", "Home/!Wizard/Step" }, host.Root.Journal.Entries.Select(e => e.Path), "Expected going back to close the dialog, as for a link that names the page too.");
    }

    [TestMethod]
    public async Task A_launch_link_that_fails_in_a_dialog_over_the_default_page_must_leave_the_default_page()
    {
        using var host = CreateLaunchHost();
        FakeDialogNavigator? dialog = null;
        host.Plan.Hold = (navigator, request) =>
        {
            if (request.NameSegment.Name != "Step") return null;

            dialog = (FakeDialogNavigator?)navigator.Parent;
            return Task.FromException(new InvalidOperationException("The view cannot be created"));
        };

        await StartWithAsync(host, "!Wizard/Step");

        Assert.IsNotNull(dialog, "Expected the link to open its dialog before it failed.");
        Assert.IsFalse(dialog.IsOpen, "Expected the dialog of the link to be closed.");
        Assert.AreEqual("Home", host.Root.ActualRoute.ToPath(), "Expected the default page to be the only one shown.");
        Assert.AreSequenceEqual(new[] { "Home" }, host.Root.Journal.Entries.Select(e => e.Path), "Expected the history to have the default page.");
        Assert.ContainsSingle(host.Root.Requests, "Expected the default page, which is shown already, not to be created again.");
    }

    [TestMethod]
    public async Task A_launch_link_whose_route_cannot_be_read_must_give_way_to_the_default_page()
    {
        using var host = CreateLaunchHost(services =>
        {
            services.RemoveAll<BuildingMap>();
            services.AddSingleton<BuildingMap>(_ => throw new InvalidOperationException("The data map cannot be created"));
        });

        await StartWithAsync(host, "Building/b1");

        Assert.AreSequenceEqual(new[] { "Home" }, host.Root.Journal.Entries.Select(e => e.Path), "Expected the application to show a page whatever reading the link does.");
    }

    [TestMethod]
    [DataRow("Home/!Wizard/Step")]
    [DataRow("Second/!Wizard/Step")]
    public async Task A_launch_link_that_fails_inside_its_dialog_must_not_leave_the_dialog_over_the_default_page(string path)
    {
        using var host = CreateLaunchHost();
        FakeDialogNavigator? dialog = null;
        host.Plan.Hold = (navigator, request) =>
        {
            if (request.NameSegment.Name != "Step") return null;

            dialog = (FakeDialogNavigator?)navigator.Parent;
            return Task.FromException(new InvalidOperationException("The view cannot be created"));
        };

        await StartWithAsync(host, path);

        Assert.IsNotNull(dialog, "Expected the link to open its dialog before it failed.");
        Assert.IsFalse(dialog.IsOpen, "Expected the dialog of the link to be closed.");
        Assert.AreEqual("Home", host.Root.ActualRoute.ToPath(), "Expected the default page to be the only one shown.");
        Assert.AreSequenceEqual(new[] { "Home" }, host.Root.Journal.Entries.Select(e => e.Path), "Expected the history to have the default page.");
    }

    [TestMethod]
    public async Task A_launch_link_that_fails_below_a_dialog_that_refuses_to_close_must_not_close_the_dialog_around_it()
    {
        FakeNavigator? root = null;
        FakeDialogNavigator? outer = null;
        FakeDialogNavigator? inner = null;
        using var host = CreateLaunchHost(services =>
        {
            services.RemoveAll<IAuthorizationService>();
            services.AddSingleton<IAuthorizationService>(new PredicateAuthorizationService(_ =>
            {
                // A second dialog comes over the dialog of the link before the page inside it is shown, so the page
                // cannot be shown while the second one refuses to close
                if (inner is null && root!.LeafNavigator is FakeNavigator { Parent: FakeDialogNavigator dialog } page)
                {
                    outer = dialog;
                    inner = (FakeDialogNavigator)page.Region.Scope.CreateDialogScope((DialogSegment)dialog.Region.Segment, page).Region.Navigator;
                    inner.RefusesToClose = true;
                }

                return true;
            }));
        });
        root = host.Root;

        await StartWithAsync(host, "Home/!Wizard/Step");

        Assert.IsNotNull(outer, "Expected the link to open its dialog before it failed.");
        Assert.AreEqual(0, outer.CloseCount, "Expected the dialog around the one that refuses to close to stay.");
        Assert.AreSame(inner, host.Root.LeafNavigator, "Expected the dialog that stays to remain a part of what is shown.");
    }

    [TestMethod]
    public async Task A_launch_link_that_fails_in_a_dialog_that_refuses_to_close_must_keep_the_page_under_the_dialog()
    {
        var logs = new FakeLoggerProvider();
        using var host = CreateLaunchHost(services => services.AddSingleton<ILoggerProvider>(logs));
        FakeDialogNavigator? dialog = null;
        host.Plan.Hold = (navigator, request) =>
        {
            if (request.NameSegment.Name != "Step") return null;

            dialog = (FakeDialogNavigator)navigator.Parent!;
            dialog.RefusesToClose = true;
            return Task.FromException(new InvalidOperationException("The view cannot be created"));
        };

        await StartWithAsync(host, "Second/!Wizard/Step");

        Assert.IsNotNull(dialog, "Expected the link to open its dialog before it failed.");
        Assert.IsTrue(dialog.IsOpen, "Expected the dialog that refuses to close to stay.");
        Assert.AreEqual("Second/!Wizard", host.Root.ActualRoute.ToPath(), "Expected the page to stay under its dialog, as for any other navigation that a dialog refuses.");
        Assert.Contains(
            "The default page is not opened in the place of Second/!Wizard/Step: The dialog 'Wizard' did not close",
            logs.Collector.GetSnapshot().Select(entry => entry.Message),
            "Expected the log to tell why the default page is not shown.");
    }

    [TestMethod]
    public async Task A_launch_link_that_fails_below_the_default_page_must_record_the_default_page()
    {
        using var host = CreateLaunchHost();
        host.Plan.Hold = (_, request) => request.NameSegment.Name == "Reports"
            ? Task.FromException(new InvalidOperationException("The view cannot be created"))
            : null;

        await StartWithAsync(host, "Home/Reports");

        Assert.AreSequenceEqual(new[] { "Home" }, host.Root.Journal.Entries.Select(e => e.Path), "Expected the history to have the page that the application starts with.");
    }

    /// <summary>
    /// Keeps what is logged.
    /// </summary>
    private sealed class RecordingLogger : ILogger
    {
        public List<string> Messages { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
         => Messages.Add(formatter(state, exception));
    }

    [TestMethod]
    public async Task A_launch_link_that_the_user_went_back_from_must_not_give_way_to_the_default_page()
    {
        var slow = new TaskCompletionSource<Building>();
        using var host = CreateLaunchHost(services => services.AddSingleton(new BuildingServer { Answer = _ => slow.Task }));
        // The history has a page to go back to while the building of the link loads
        host.Root.Journal.Record(host.Root.ParseRoute("Second"), HistoryMode.Push);
        host.Root.Journal.Record(host.Root.ParseRoute("Home/Reports"), HistoryMode.Push);
        var start = StartWithAsync(host, "Building/b1/Menu");

        var back = await host.Root.GoBackAsync(this);
        slow.SetResult(new Building("b1", "Hall"));
        await start;

        Assert.IsTrue(back.Success, "Expected the previous page to be shown.");
        Assert.AreEqual("Second", host.Root.ActualRoute.ToPath(), "Expected the page that the user went to to stay.");
        Assert.AreEqual(0, host.Root.Journal.CurrentIndex, "Expected the history to be where the move went.");
    }

    [TestMethod]
    public async Task A_link_that_the_user_went_back_from_must_not_be_logged_as_one_that_could_not_be_opened()
    {
        var slow = new TaskCompletionSource<Building>();
        var server = new BuildingServer { Answer = id => id == "b2" ? slow.Task : Task.FromResult(new Building(id, "Hall")) };
        using var host = TestRoutes.CreateHost(server, null, options => options with { DeepLinkScheme = "ecierge-console" });
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        await host.Root.NavigateRouteAsync(this, "Login");
        var source = new RunningSource();
        var log = new RecordingLogger();
        new DeepLinkReceiver(source, log).Connect(host.Root, 1);
        source.Receive("ecierge-console://Building/b2/Menu");

        await host.Root.GoBackAsync(this);
        slow.SetResult(new Building("b2", "Hall"));

        Assert.AreEqual("Building/b1/Menu", host.Root.ActualRoute.ToPath(), "Expected the page that the user went to to stay.");
        Assert.IsEmpty(log.Messages, "Expected no warning about a link that the user left: it did not fail.");
    }

    [TestMethod]
    [DataRow("com.example.auth://callback?code=secret", "com.example.auth://callback/")]
    [DataRow("com.example.auth:/callback#id_token=secret", "com.example.auth:/callback")]
    [DataRow("https://user:secret@console.example.com/Nope?code=secret#secret", "https://console.example.com/Nope")]
    public void A_link_that_cannot_be_opened_must_be_logged_without_its_secrets(string link, string named)
    {
        using var host = CreateHost();
        var source = new RunningSource();
        var log = new RecordingLogger();
        new DeepLinkReceiver(source, log).Connect(host.Root, 1);

        source.Receive(link);

        Assert.AreEqual($"The link {named} could not be opened", Assert.ContainsSingle(log.Messages), "Expected the link to be named without what can hold a secret.");
    }

    [TestMethod]
    public void A_link_whose_page_fails_must_be_logged_with_the_exception()
    {
        var logs = new FakeLogCollector();
        var error = new InvalidOperationException("The server is down");
        using var host = CreateHost(services => services.AddSingleton(new BuildingServer { Answer = _ => Task.FromException<Building>(error) }));
        var source = new RunningSource();
        new DeepLinkReceiver(source, new FakeLogger(logs)).Connect(host.Root, 1);

        source.Receive("ecierge-console://Building/b1/Menu");

        var record = Assert.ContainsSingle(logs.GetSnapshot(), "Expected one entry about the link.");
        Assert.AreEqual(LogLevel.Error, record.Level, "Expected a page that fails to be an error, unlike a link that names no page.");
        Assert.AreSame(error, record.Exception, "Expected the cause to be in the log.");
    }

    private sealed class NoWindow : IDeepLinkTargetSelector
    {
        public IEnumerable<Navigator> Select(Uri link, IReadOnlyList<Navigator> roots) => throw new InvalidOperationException("No window");
    }

    [TestMethod]
    [DataRow(true, "Failed to choose the window for the link https://console.example.com/Building/b1", DisplayName = "no window can be chosen")]
    [DataRow(false, "Failed to open the link https://console.example.com/Building/b1", DisplayName = "opening throws")]
    public void A_link_that_throws_must_be_logged_without_its_secrets(bool isSelectorFailing, string message)
    {
        using var host = CreateHost(services =>
        {
            if (isSelectorFailing)
            {
                services.AddSingleton<IDeepLinkTargetSelector>(new NoWindow());
            }
            else
            {
                services.RemoveAll<BuildingMap>();
                services.AddSingleton<BuildingMap>(_ => throw new InvalidOperationException("The data map cannot be created"));
            }
        });
        var source = new RunningSource();
        var log = new RecordingLogger();
        new DeepLinkReceiver(source, log).Connect(host.Root, 1);

        source.Receive("https://user:secret@console.example.com/Building/b1?code=secret#secret");

        Assert.AreEqual(message, Assert.ContainsSingle(log.Messages), "Expected the link to be named without what can hold a secret.");
    }

    [TestMethod]
    public async Task The_reason_of_a_link_that_is_not_of_the_application_must_not_hold_its_secrets()
    {
        using var host = CreateHost();

        var response = await host.Root.NavigateToLinkAsync(this, new Uri("com.example.auth://callback?code=secret"));

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected a failure.");
        Assert.AreEqual("'com.example.auth://callback/' is not a link to a page of the application", Assert.ContainsSingle(failed.Errors), "Expected the reason, which applications log, to name the link without its secret.");
    }

    [TestMethod]
    public async Task The_failure_of_a_link_with_a_password_in_it_must_not_hold_the_password()
    {
        using var host = CreateHost();

        var response = await host.Root.NavigateToLinkAsync(this, new Uri("ecierge-console://user:secret@Building/b1"));

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected a failure.");
        Assert.AreEqual("'ecierge-console://building/b1' is not a link to a page of the application", Assert.ContainsSingle(failed.Errors), "Expected the reason, which applications log, to name the link without its user and password.");
        Assert.IsNull(failed.Error, "Expected the route of the link not to be read, because its exception would name the password.");
        Assert.IsEmpty(host.Root.Requests, "Expected no navigation.");
    }

    [TestMethod]
    public void A_link_that_waits_for_the_thread_of_its_window_must_not_be_opened_by_a_navigator_that_was_removed()
    {
        var source = new RunningSource();
        using var host = CreateHost();
        var replacement = OpenAnotherWindow(host);
        var receiver = new DeepLinkReceiver(source, NullLogger.Instance);
        var disconnect = receiver.Connect(host.Root, 1);
        var dispatcher = host.Services.GetRequiredService<ImmediateDispatcher>();
        var queue = new TaskCompletionSource();
        dispatcher.HasThreadAccess = false;
        dispatcher.HoldNextAction = queue.Task;
        source.Receive("ecierge-console://Building/b1/Assets");

        disconnect();
        receiver.Connect(replacement, 1);
        queue.SetResult();

        Assert.IsEmpty(host.Root.Requests, "Expected the navigator that the window no longer has to open nothing.");
        Assert.IsEmpty(host.Root.Journal.Entries, "Expected the history of the removed navigator to stay as it was.");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task A_building_that_cannot_be_loaded_must_leave_the_same_page_for_a_link_as_for_a_route(bool isLink)
    {
        var server = new BuildingServer();
        using var host = TestRoutes.CreateHost(server, null, options => options with { DeepLinkScheme = "ecierge-console" });
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        server.IsDown = true;

        var response = isLink
            ? await host.Root.NavigateToLinkAsync(this, new Uri("ecierge-console://Building/b2/Assets"))
            : await host.Root.NavigateRouteAsync(this, "Building/b2/Assets");

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the navigation to fail.");
        Assert.IsNotNull(failed.Retry, "Expected the page to be opened again from where it stopped.");
        Assert.AreEqual("Building/b2", host.Root.ActualRoute.ToPath(), "Expected the page of the building that could not be loaded to stay.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Menu", "Building/b2" }, host.Root.Journal.Entries.Select(e => e.Path), "Expected the history to follow what is on the screen.");
    }
}
