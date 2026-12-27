namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Tests.Doubles;

using Microsoft.Extensions.DependencyInjection;

// Inside Ecierge.Uno, a plain Uno.* name would resolve to the Ecierge.Uno namespace
using global::Uno.Extensions.Equality;

/// <summary>
/// How a data map turns what a route holds under the name of a data segment into the handle of the entity, and how it
/// shares one handle between the pages of the segment.
/// </summary>
[TestClass, UnitTestCategory, NavigationTestCategory]
public class NavigationDataMapTests
{
    private const string Name = "BuildingInfo";

    private readonly BuildingServer server = new();

    private BuildingMap Map => new(server);

    private static INavigationData DataWith(object value) => NavigationData.Empty.Add(Name, value);

    /// <summary>
    /// Opens the shell with the handle of the building b1 in its data, and then the building b2 in the shell.
    /// </summary>
    /// <returns>The navigator of the region of the shell.</returns>
    private async Task<Navigator> OpenShellWithAnotherBuildingAsync(NavigationTestHost host)
    {
        Assert.IsTrue(host.Root.TryResolveRoute("Shell/Building/b1", null, out var building, out _), "Expected the route to be read.");
        await host.Root.NavigateRouteAsync(this, "Shell", DataWith(building.Route.Data[Name]));
        var shell = host.Root.ChildNavigator!;
        await shell.NavigateRouteAsync(this, "Building/b2");
        return shell;
    }

    private const string RoomName = "RoomInfo";

    private const string HallName = "HallInfo";

    private const string HallTextName = "HallText";

    private const string WingName = "WingInfo";

    [ImplicitKeys(IsEnabled = false)]
    private sealed record Room(string BuildingId, string Id);

    /// <summary>A room is found by its id inside the building that the route names before it.</summary>
    private sealed class RoomMap(List<string> requests, BuildingServer? server = null) : NavigationDataMap<Room>
    {
        public override Task<Room> LoadEntityAsync(string primitive)
         => throw new InvalidOperationException("A room is found inside a building, so its value alone is not enough.");

        public override Task<Room> LoadEntityAsync(string primitive, INavigationData data)
        {
            if (server is { IsDown: true }) return Task.FromException<Room>(new HttpRequestException("The server is down"));

            data.TryGetValue(Name, out var building);
            var buildingId = ((INavigationEntity)building!).Primitive;
            requests.Add($"{buildingId}/{primitive}");
            return Task.FromResult(new Room(buildingId, primitive));
        }

        protected override string ToPrimitive(Room entity) => entity.Id;
    }

    private const string CityName = "CityInfo";

    [ImplicitKeys(IsEnabled = false)]
    private sealed record City(string Id);

    [ImplicitKeys(IsEnabled = false)]
    private sealed record CityBuilding(string CityId, string Id);

    private sealed class CityMap : NavigationDataMap<City>
    {
        public override Task<City> LoadEntityAsync(string primitive) => Task.FromResult(new City(primitive));

        protected override string ToPrimitive(City entity) => entity.Id;
    }

    /// <summary>A building is found by its id inside the city that the route names before it.</summary>
    private sealed class CityBuildingMap : NavigationDataMap<CityBuilding>
    {
        public override Task<CityBuilding> LoadEntityAsync(string primitive)
         => throw new InvalidOperationException("A building is found inside a city, so its value alone is not enough.");

        public override Task<CityBuilding> LoadEntityAsync(string primitive, INavigationData data)
         => Task.FromResult(new CityBuilding(((INavigationEntity)data[CityName]).Primitive, primitive));

        protected override string ToPrimitive(CityBuilding entity) => entity.Id;
    }

    /// <summary>
    /// Creates a host with a city, the buildings of the city, and the rooms of a building, every one found inside the
    /// one before it.
    /// </summary>
    private NavigationTestHost CreateCityHost()
     => NavigationTestHost.Create(
            (views, data, routes) =>
            {
                views.Register(new ViewMap<PageView>());
                data.Register<CityMap>();
                data.Register<CityBuildingMap>();
                data.Register<RoomMap>();
                routes.Register((v, d) => [
                    new NameSegment(
                        "City",
                        v[typeof(PageView)],
                        new DataSegment(
                            CityName,
                            d[typeof(City)],
                            true,
                            new NameSegment(
                                "Building",
                                v[typeof(PageView)],
                                new DataSegment(
                                    Name,
                                    d[typeof(CityBuilding)],
                                    true,
                                    new NameSegment("Room", v[typeof(PageView)], new DataSegment(RoomName, d[typeof(Room)]))))))
                ]);
            },
            services => services.AddSingleton(new List<string>()));

    private INavigationData RouteOfBuilding(string buildingId) => DataWith(Map.CreateEntity(buildingId));

    private const string OfficeName = "OfficeInfo";

    /// <summary>No segment is named after it.</summary>
    private const string TenantName = "TenantId";

    [ImplicitKeys(IsEnabled = false)]
    private sealed record Office(string TenantId, string Id);

    /// <summary>An office is found by its id in the tenant that the data of the route names.</summary>
    private sealed class OfficeMap : NavigationDataMap<Office>
    {
        public override Task<Office> LoadEntityAsync(string primitive)
         => throw new InvalidOperationException("An office is found in a tenant, so its value alone is not enough.");

        public override Task<Office> LoadEntityAsync(string primitive, INavigationData data)
         => Task.FromResult(new Office((string)data[TenantName], primitive));

        protected override string ToPrimitive(Office entity) => entity.Id;
    }

    private static NavigationTestHost CreateOfficeHost()
     => NavigationTestHost.Create(
            (views, data, routes) =>
            {
                views.Register(new ViewMap<PageView>());
                data.Register<OfficeMap>();
                routes.Register((v, d) => [new NameSegment("Office", v[typeof(PageView)], new DataSegment(OfficeName, d[typeof(Office)]))]);
            });

    /// <summary>
    /// Creates a host with a building and its rooms and halls, a wing, and the dialogs that edit a room or a building.
    /// </summary>
    /// <param name="requests">Collects the rooms that the map of the rooms loads.</param>
    /// <param name="inShell">Puts the pages in the region of the page Shell, as an application puts them in its shell.</param>
    private NavigationTestHost CreateRoomHost(List<string> requests, bool inShell = false)
     => NavigationTestHost.Create(
            (views, data, routes) =>
            {
                views.Register(new ViewMap<PageView>());
                data.Register<BuildingMap>();
                data.Register<RoomMap>();
                data.Register<HallNameMap>();
                routes.Register((v, d) =>
                {
                    NameSegment[] pages = [
                        new NameSegment(
                            "Building",
                            v[typeof(PageView)],
                            new DataSegment(
                                Name,
                                d[typeof(Building)],
                                true,
                                new NameSegment("Room", v[typeof(PageView)], new DataSegment(RoomName, d[typeof(Room)])),
                                new NameSegment(
                                    "Reports",
                                    v[typeof(PageView)],
                                    nested: [new NameSegment("Report", v[typeof(PageView)], new DataSegment(RoomName, d[typeof(Room)])) { IsDefault = true }]),
                                new NameSegment("Hall", v[typeof(PageView)], new DataSegment(HallName, d[typeof(Room)])),
                                new NameSegment("HallText", v[typeof(PageView)], new DataSegment(HallTextName, d[typeof(string)])))),
                        new NameSegment("Wing", v[typeof(PageView)], new DataSegment(WingName, d[typeof(Building)]))
                    ];
                    NameSegment[] inTheShell = [
                        .. pages,
                        new DialogSegment("EditShownRoom", v[typeof(PageView)], new DataSegment(RoomName, d[typeof(Room)], true, new NameSegment("Photos", v[typeof(PageView)])))
                    ];
                    return [
                        .. inShell ? [new NameSegment("Shell", v[typeof(PageView)], nested: [.. inTheShell])] : pages,
                        new DialogSegment("EditRoom", v[typeof(PageView)], new DataSegment(RoomName, d[typeof(Room)], true, new NameSegment("Photos", v[typeof(PageView)]))),
                        new DialogSegment("EditBuilding", v[typeof(PageView)], new DataSegment(Name, d[typeof(Building)])),
                        new DialogSegment("Note", v[typeof(PageView)], new DataSegment("NoteInfo", d[typeof(Room)], true, new NameSegment("Line", v[typeof(PageView)], new DataSegment("LineInfo", d[typeof(Room)])))),
                        new DialogSegment("BrowseRoom", v[typeof(PageView)], new DataSegment(RoomName, d[typeof(Room)], true, new NameSegment("Documents", v[typeof(PageView)]), new NameSegment("Photos", v[typeof(PageView)])))
                    ];
                });
            },
            services =>
            {
                services.AddSingleton(server);
                services.AddSingleton(requests);
            });

    [TestMethod]
    public async Task A_handle_must_not_be_reused_inside_another_parent()
    {
        using var host = CreateRoomHost([]);
        Assert.IsTrue(host.Root.TryResolveRoute("Building/b1/Room/r1", null, out var first, out _), "Expected the route to be read.");

        Assert.IsTrue(host.Root.TryResolveRoute("Building/b2/Room/r1", first.Route.Data, out var second, out _), "Expected the route to be read.");
        var room = (NavigationEntity<Room>)second.Route.Data[RoomName];

        Assert.AreNotSame(first.Route.Data[RoomName], room, "Expected a handle of its own.");
        Assert.AreEqual("b2", (await room.GetAsync()).BuildingId, "Expected the room of the building that the route names.");
    }

    [TestMethod]
    public async Task A_handle_of_a_dialog_must_not_be_reused_over_another_page()
    {
        using var host = CreateRoomHost([]);
        Assert.IsTrue(host.Root.TryResolveRoute("Building/b1/!EditRoom/r1", null, out var first, out _), "Expected the route to be read.");

        Assert.IsTrue(host.Root.TryResolveRoute("Building/b2/!EditRoom/r1", first.Route.Data, out var second, out _), "Expected the route to be read.");
        var room = await ((NavigationEntity<Room>)second.Route.Data[RoomName]).GetAsync();

        Assert.AreEqual("b2", room.BuildingId, "Expected the room of the building that the dialog is opened over.");
    }

    [TestMethod]
    public void A_dialog_must_share_the_handle_of_the_page_that_it_is_opened_over()
    {
        using var host = CreateRoomHost([]);
        Assert.IsTrue(host.Root.TryResolveRoute("Building/b1/Room/r1", null, out var page, out _), "Expected the route to be read.");

        Assert.IsTrue(host.Root.TryResolveRoute("Building/b1/Room/r1/!EditRoom/r1", page.Route.Data, out var dialog, out _), "Expected the route to be read.");

        Assert.AreSame(page.Route.Data[RoomName], dialog.Route.Data[RoomName], "Expected a reload from the dialog to be seen by the page.");
    }

    [TestMethod]
    public void A_handle_must_be_shared_while_its_parent_is_the_same()
    {
        using var host = CreateRoomHost([]);
        Assert.IsTrue(host.Root.TryResolveRoute("Building/b1/Room/r1", null, out var first, out _), "Expected the route to be read.");

        Assert.IsTrue(host.Root.TryResolveRoute("Building/B1/Room/r1", first.Route.Data, out var second, out _), "Expected the route to be read.");

        Assert.AreSame(first.Route.Data[RoomName], second.Route.Data[RoomName], "Expected the handle of the room to be shared.");
    }

    [TestMethod]
    [DataRow("t1")]
    [DataRow("t2")]
    public async Task A_handle_must_load_with_the_value_that_no_segment_is_named_after(string tenant)
    {
        using var host = CreateOfficeHost();
        Assert.IsTrue(host.Root.TryResolveRoute("Office/o1", NavigationData.Empty.Add(TenantName, "t1"), out var first, out _), "Expected the route to be read.");

        Assert.IsTrue(host.Root.TryResolveRoute("Office/o1", first.Route.Data.SetItem(TenantName, tenant), out var second, out _), "Expected the route to be read.");
        var office = (NavigationEntity<Office>)second.Route.Data[OfficeName];

        Assert.AreEqual(tenant == "t1", ReferenceEquals(first.Route.Data[OfficeName], office), "Expected the handle to be shared only while the tenant is the same.");
        Assert.AreEqual(tenant, (await office.GetAsync()).TenantId, "Expected the office of the tenant that the route holds.");
    }

    [TestMethod]
    public async Task A_handle_of_a_nested_navigation_must_get_the_parents_that_a_view_without_a_view_model_shows()
    {
        using var host = CreateRoomHost([]);
        Assert.IsTrue(host.Root.TryResolveRoute("Building/b1", null, out var building, out _), "Expected the route to be read.");
        await host.Root.NavigateRouteAsync(this, building.Route);
        var roomSegment = host.Services.GetRequiredService<IRouteRegistry>().RootSegment["Building"].DataSegment!["Room"];

        var route = roomSegment.BuildDefaultRoute(host.Root.LeafNavigator.ServiceProvider, "r1");
        var room = await ((NavigationEntity<Room>)route.Data[RoomName]).GetAsync();

        Assert.AreEqual("b1", room.BuildingId, "Expected the room to be looked for in the building that is shown.");
    }

    [TestMethod]
    [DataRow("Room")]
    [DataRow("Reports")]
    public async Task A_handle_made_from_navigation_data_must_get_the_parents_that_are_shown(string page)
    {
        using var host = CreateRoomHost([]);
        Assert.IsTrue(host.Root.TryResolveRoute("Building/b1", null, out var building, out _), "Expected the route to be read.");
        await host.Root.NavigateRouteAsync(this, building.Route);
        var segment = host.Services.GetRequiredService<IRouteRegistry>().RootSegment["Building"].DataSegment![page];

        var route = segment.BuildDefaultRoute(host.Root.LeafNavigator.ServiceProvider, NavigationData.Empty.Add(RoomName, "r1"));
        var room = await ((NavigationEntity<Room>)route.Data[RoomName]).GetAsync();

        Assert.AreEqual("b1", room.BuildingId, "Expected the room to be looked for in the building that is shown.");
        Assert.IsFalse(route.Data.ContainsKey(Name), "Expected the route to hold only what was given.");
    }

    [TestMethod]
    [DataRow(true, DisplayName = "the shell holds the building that its region showed before")]
    [DataRow(false, DisplayName = "the shell holds no building")]
    public async Task A_dialog_requested_through_a_shell_must_get_the_building_that_the_region_of_the_shell_shows(bool isShownBefore)
    {
        using var host = CreateRoomHost([], inShell: true);
        await host.Root.NavigateRouteAsync(this, isShownBefore ? "Shell/Building/b1" : "Shell");
        await host.Root.ChildNavigator!.NavigateRouteAsync(this, "Building/b2");

        var response = await host.Root.NavigateDialogSegmentAsync(this, "EditRoom", "r1");
        var room = await ((NavigationEntity<Room>)host.Root.ActualRoute.Data[RoomName]).GetAsync();

        Assert.IsTrue(response.Success, "Expected the dialog to open.");
        Assert.AreEqual("b2", room.BuildingId, "Expected the room to be looked for in the building that the dialog is opened over.");
    }

    [TestMethod]
    [DataRow("!EditRoom/r1", false, DisplayName = "by its text")]
    [DataRow("!EditRoom/r1", true, DisplayName = "by its route")]
    [DataRow("!EditRoom/r1/Photos", false, DisplayName = "with a page inside it")]
    public async Task A_dialog_requested_from_the_root_must_get_the_building_that_it_is_opened_over(string dialog, bool asRoute)
    {
        using var host = CreateRoomHost([]);
        await host.Root.NavigateRouteAsync(this, "Building/b1");

        var response = asRoute
            ? await host.Root.NavigateRouteAsync(this, host.Root.ParseRoute(dialog))
            : await host.Root.NavigateRouteAsync(this, dialog);
        var room = await ((NavigationEntity<Room>)host.Root.ActualRoute.Data[RoomName]).GetAsync();

        Assert.IsTrue(response.Success, "Expected the dialog to open.");
        Assert.AreEqual("b1", room.BuildingId, "Expected the room to be looked for in the building that the dialog is opened over.");
    }

    [TestMethod]
    public async Task A_dialog_requested_by_text_inside_a_shell_must_get_the_building_that_the_region_of_the_shell_shows()
    {
        using var host = CreateRoomHost([], inShell: true);
        await host.Root.NavigateRouteAsync(this, "Shell/Building/b1");
        var shell = host.Root.ChildNavigator!;
        await shell.NavigateRouteAsync(this, "Building/b2");

        var response = await shell.NavigateRouteAsync(this, "!EditRoom/r1");
        var room = await ((NavigationEntity<Room>)host.Root.ActualRoute.Data[RoomName]).GetAsync();

        Assert.IsTrue(response.Success, "Expected the dialog to open.");
        Assert.AreEqual("b2", room.BuildingId, "Expected the room to be looked for in the building that the dialog is opened over.");
    }

    [TestMethod]
    public async Task A_building_that_is_given_to_a_dialog_must_win_over_the_one_that_it_is_opened_over()
    {
        using var host = CreateRoomHost([]);
        await host.Root.NavigateRouteAsync(this, "Building/b1");

        var response = await host.Root.NavigateRouteAsync(this, "!EditRoom/r1", DataWith(Map.CreateEntity("b2")));
        var room = await ((NavigationEntity<Room>)host.Root.ActualRoute.Data[RoomName]).GetAsync();

        Assert.IsTrue(response.Success, "Expected the dialog to open.");
        Assert.AreEqual("b2", room.BuildingId, "Expected the building that is given and not the one that is shown.");
    }

    [TestMethod]
    public async Task A_building_that_is_written_in_the_route_of_a_dialog_must_win_over_the_one_that_is_given()
    {
        using var host = CreateRoomHost([]);

        var response = await host.Root.NavigateRouteAsync(this, "Building/b2/!EditRoom/r1", DataWith(Map.CreateEntity("b1")));
        var room = await ((NavigationEntity<Room>)host.Root.ActualRoute.Data[RoomName]).GetAsync();

        Assert.IsTrue(response.Success, "Expected the dialog to open.");
        Assert.AreEqual("b2", room.BuildingId, "Expected the building of the page below the dialog.");
    }

    [TestMethod]
    public async Task A_building_that_is_given_to_a_dialog_must_win_also_after_a_page_is_added_to_the_route()
    {
        using var host = CreateRoomHost([], inShell: true);
        var shell = await OpenShellWithAnotherBuildingAsync(host);
        var photos = host.Services.GetRequiredService<IRouteRegistry>().RootSegment["EditRoom"].DataSegment!["Photos"];
        var route = shell.ParseRoute("!EditRoom/r1", DataWith(host.Root.Route.Data[Name])).Add(photos);

        var response = await shell.NavigateRouteAsync(this, route);
        var room = await ((NavigationEntity<Room>)host.Root.ActualRoute.Data[RoomName]).GetAsync();

        Assert.IsTrue(response.Success, "Expected the dialog to open with its page.");
        Assert.AreEqual("b1", room.BuildingId, "Expected the building that is given and not the one that is shown.");
    }

    [TestMethod]
    public async Task A_building_that_is_written_in_a_tail_that_is_joined_must_win_over_the_one_given_to_the_prefix()
    {
        using var host = CreateRoomHost([], inShell: true);
        await host.Root.NavigateRouteAsync(this, "Shell/Building/b1");
        var shell = host.Root.ChildNavigator!;
        var prefix = host.Root.ParseRoute("Shell", DataWith(Map.CreateEntity("b1")));
        var tail = shell.ParseRoute("Building/b2/!EditRoom/r1");

        var response = await host.Root.NavigateToAsync(this, prefix.Join(tail));
        var room = await ((NavigationEntity<Room>)host.Root.ActualRoute.Data[RoomName]).GetAsync();

        Assert.IsTrue(response.Success, "Expected the dialog to open.");
        Assert.AreEqual("b2", room.BuildingId, "Expected the building that the tail writes and not the one that is given to the prefix.");
    }

    [TestMethod]
    public async Task A_building_that_is_added_to_a_route_must_win_over_the_one_given_to_it()
    {
        using var host = CreateRoomHost([], inShell: true);
        await host.Root.NavigateRouteAsync(this, "Shell/Building/b1");
        var registry = host.Services.GetRequiredService<IRouteRegistry>();
        var building = registry.RootSegment["Shell"]["Building"].DataSegment!;
        var editedRoom = registry.RootSegment["EditRoom"].DataSegment!;
        var route = host.Root.ParseRoute("Shell", DataWith(Map.CreateEntity("b1"))).Add(building, "b2").Add(editedRoom, "r1");

        var response = await host.Root.NavigateToAsync(this, route);
        var room = await ((NavigationEntity<Room>)host.Root.ActualRoute.Data[RoomName]).GetAsync();

        Assert.IsTrue(response.Success, "Expected the dialog to open.");
        Assert.AreEqual("b2", room.BuildingId, "Expected the building that was added and not the one that is given to the route.");
    }

    /// <summary>How a caller gives a building to the dialog that edits a room.</summary>
    public enum GivenTo
    {
        /// <summary>With the text of the route.</summary>
        Text,

        /// <summary>With the dialog segment.</summary>
        Segment,

        /// <summary>With a route that is read before it is navigated.</summary>
        Route,

        /// <summary>With a route from the root that is shown as a whole.</summary>
        WholeRoute
    }

    [TestMethod]
    [DataRow(GivenTo.Text, DisplayName = "with the text of the route")]
    [DataRow(GivenTo.Segment, DisplayName = "with the dialog segment")]
    [DataRow(GivenTo.Route, DisplayName = "with a route that was read")]
    [DataRow(GivenTo.WholeRoute, DisplayName = "with a route from the root")]
    public async Task A_building_that_is_given_to_a_dialog_must_win_also_when_it_is_the_handle_that_a_page_above_holds(GivenTo givenTo)
    {
        using var host = CreateRoomHost([], inShell: true);
        var shell = await OpenShellWithAnotherBuildingAsync(host);
        var given = DataWith(host.Root.Route.Data[Name]);

        var response = givenTo switch
        {
            GivenTo.Text => await shell.NavigateRouteAsync(this, "!EditRoom/r1", given),
            GivenTo.Segment => await shell.NavigateDialogSegmentAsync(this, "EditRoom", given.Add(RoomName, "r1")),
            GivenTo.Route => await shell.NavigateRouteAsync(this, shell.ParseRoute("!EditRoom/r1", given)),
            _ => await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Shell/!EditRoom/r1", given))
        };
        var room = await ((NavigationEntity<Room>)host.Root.ActualRoute.Data[RoomName]).GetAsync();

        Assert.IsTrue(response.Success, "Expected the dialog to open.");
        Assert.AreEqual("b1", room.BuildingId, "Expected the building that is given and not the one that is shown.");
    }

    [TestMethod]
    [DataRow(true, false, DisplayName = "a given building, over the page that is still shown")]
    [DataRow(true, true, DisplayName = "a given building, after the user left the page")]
    [DataRow(false, false, DisplayName = "no building given, over the page that is still shown")]
    [DataRow(false, true, DisplayName = "no building given, after the user left the page")]
    public async Task A_retry_of_a_dialog_must_use_a_given_building_else_the_one_of_the_page(bool isGiven, bool isPageLeft)
    {
        var requests = new List<string>();
        using var host = CreateRoomHost(requests, inShell: true);
        var shell = await OpenShellWithAnotherBuildingAsync(host);
        var given = isGiven ? DataWith(host.Root.Route.Data[Name]) : null;
        server.IsDown = true;
        var failed = (NavigationFailedResponse)await shell.NavigateRouteAsync(this, "!EditShownRoom/r1/Photos", given);
        server.IsDown = false;
        var dialog = shell.LeafNavigator;
        while (dialog is not FakeDialogNavigator) dialog = dialog.Parent!;
        ((FakeDialogNavigator)dialog).CloseByUser();
        if (isPageLeft) await shell.NavigateRouteAsync(this, "Wing/w1");

        var response = await failed.Retry!();

        Assert.IsTrue(response.Success, "Expected the retry to succeed once the server is back.");
        Assert.AreSequenceEqual(new[] { isGiven ? "b1/r1" : "b2/r1" }, requests, "Expected the given building, else the one of the page below the dialog.");
    }

    [TestMethod]
    [DataRow(false, DisplayName = "the dialog")]
    [DataRow(true, DisplayName = "a page that was shown inside the dialog later")]
    public async Task The_history_must_open_a_dialog_again_with_the_building_that_it_was_given(bool isPageInside)
    {
        using var host = CreateRoomHost([]);
        await host.Root.NavigateRouteAsync(this, "Building/b1");
        await host.Root.NavigateRouteAsync(this, "!EditRoom/r1", DataWith(Map.CreateEntity("b2")));
        var room = (NavigationEntity<Room>)host.Root.ActualRoute.Data[RoomName];
        await room.GetAsync();
        if (isPageInside) await host.Root.LeafNavigator.NavigateRouteAsync(this, "Photos");
        var steps = isPageInside ? 2 : 1;
        await host.Root.GoBackAsync(this, steps);

        var response = await host.Root.GoForwardAsync(this, steps);
        var reopened = (NavigationEntity<Room>)host.Root.ActualRoute.Data[RoomName];

        Assert.IsTrue(response.Success, "Expected the dialog to open again.");
        Assert.AreEqual("b2", (await reopened.GetAsync()).BuildingId, "Expected the building that was given and not the one that is shown.");
        Assert.AreSame(room, reopened, "Expected the history to keep the handle of the room, so that it is not requested again.");
    }

    [TestMethod]
    public async Task The_history_must_give_a_dialog_its_given_building_also_when_it_shows_the_page_below_it_again()
    {
        using var host = CreateRoomHost([]);
        await host.Root.NavigateRouteAsync(this, "Building/b1");
        await host.Root.NavigateRouteAsync(this, "!EditRoom/r1", DataWith(Map.CreateEntity("b2")));
        await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Wing/w1"));

        var response = await host.Root.GoBackAsync(this);
        var room = await ((NavigationEntity<Room>)host.Root.ActualRoute.Data[RoomName]).GetAsync();

        Assert.IsTrue(response.Success, "Expected the dialog to open again.");
        Assert.AreEqual("b2", room.BuildingId, "Expected the building that was given and not the one that is shown.");
    }

    [TestMethod]
    public async Task The_history_must_not_give_a_dialog_what_a_page_inside_it_was_given_later()
    {
        using var host = CreateRoomHost([]);
        await host.Root.NavigateRouteAsync(this, "Building/b1");
        await host.Root.NavigateRouteAsync(this, "!EditRoom/r1");
        await host.Root.LeafNavigator.NavigateRouteAsync(this, "Photos", DataWith(Map.CreateEntity("b2")));
        await host.Root.GoBackAsync(this, 2);

        var response = await host.Root.GoForwardAsync(this, 2);
        var room = await ((NavigationEntity<Room>)host.Root.ActualRoute.Data[RoomName]).GetAsync();

        Assert.IsTrue(response.Success, "Expected the dialog to open again.");
        Assert.AreEqual("b1", room.BuildingId, "Expected the building that the dialog was opened over.");
    }

    /// <summary>
    /// Makes the region inside the dialog BrowseRoom a selector of its pages, and lets a test act when the region is
    /// attached, which is before the navigation that opens the dialog ends.
    /// </summary>
    private static void UseSelectorInDialog(NavigationTestHost host, Action<FakeSelectorNavigator> attached)
    {
        var childNavigatorType = host.Plan.ChildNavigatorType;
        host.Plan.ChildNavigatorType = segment =>
        {
            if (segment.Name != "BrowseRoom") return childNavigatorType(segment);

            host.Plan.Alive.OfType<FakeDialogNavigator>().Last().ChildNavigatorChanged += (_, e) =>
            {
                if (e.NewNavigator is FakeSelectorNavigator selector) attached(selector);
            };
            return typeof(FakeSelectorNavigator);
        };
    }

    private static NameSegment PageInDialog(Navigator selector, string name)
     => selector.Region.Segment.DataSegment!.Nested.Single(page => page.Name == name);

    [TestMethod]
    public async Task The_history_must_give_a_dialog_its_given_building_also_after_its_region_takes_what_its_control_shows()
    {
        using var host = CreateRoomHost([]);
        UseSelectorInDialog(host, selector => selector.TryRestoreShown(PageInDialog(selector, "Documents")));
        await host.Root.NavigateRouteAsync(this, "Building/b1");
        await host.Root.NavigateRouteAsync(this, "!BrowseRoom/r1", DataWith(Map.CreateEntity("b2")));
        var recorded = host.Root.Journal.Current!.Path;
        await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Wing/w1"));

        var response = await host.Root.GoBackAsync(this);
        var room = await ((NavigationEntity<Room>)host.Root.ActualRoute.Data[RoomName]).GetAsync();

        Assert.AreEqual("Building/b1/!BrowseRoom/r1/Documents", recorded, "Expected the history to have the page that the control shows.");
        Assert.IsTrue(response.Success, "Expected the dialog to open again.");
        Assert.AreEqual("b2", room.BuildingId, "Expected the building that was given and not the one that is shown.");
    }

    [TestMethod]
    public async Task The_history_must_give_a_dialog_its_given_building_also_after_a_page_whose_region_came_while_it_was_hidden()
    {
        using var host = CreateRoomHost([]);
        FakeSelectorNavigator? selector = null;
        UseSelectorInDialog(host, attached => selector = attached);
        await host.Root.NavigateRouteAsync(this, "Building/b1");
        await host.Root.NavigateRouteAsync(this, "!BrowseRoom/r1/Documents", DataWith(Map.CreateEntity("b2")));
        var photos = PageInDialog(selector!, "Photos");
        // The page is laid out only now, when the selector shows another page
        host.RootScope.CreateScope(selector!, photos, typeof(FakeNavigator));
        await selector!.NavigateSelectedAsync(this, photos);
        var recorded = host.Root.Journal.Current!.Path;
        await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Wing/w1"));

        var response = await host.Root.GoBackAsync(this);
        var room = await ((NavigationEntity<Room>)host.Root.ActualRoute.Data[RoomName]).GetAsync();

        Assert.AreEqual("Building/b1/!BrowseRoom/r1/Photos", recorded, "Expected the history to have the selected page.");
        Assert.IsTrue(response.Success, "Expected the dialog to open again.");
        Assert.AreEqual("b2", room.BuildingId, "Expected the building that was given and not the one that is shown.");
    }

    [TestMethod]
    [DataRow(false, DisplayName = "by the retry")]
    [DataRow(true, DisplayName = "by the route that the failure reached")]
    public async Task A_failed_page_inside_a_dialog_must_open_the_dialog_again_with_the_building_that_it_was_given(bool isReachedRoute)
    {
        using var host = CreateRoomHost([]);
        await host.Root.NavigateRouteAsync(this, "Building/b1");
        await host.Root.NavigateRouteAsync(this, "!EditRoom/r1", DataWith(Map.CreateEntity("b2")));
        server.IsDown = true;
        var failed = (NavigationFailedResponse)await host.Root.LeafNavigator.NavigateRouteAsync(this, "Photos");
        server.IsDown = false;
        var dialog = host.Root.LeafNavigator;
        while (dialog is not FakeDialogNavigator) dialog = dialog.Parent!;
        ((FakeDialogNavigator)dialog).CloseByUser();

        var response = isReachedRoute ? await host.Root.NavigateToAsync(this, failed.Route!) : await failed.Retry!();
        var room = await ((NavigationEntity<Room>)host.Root.ActualRoute.Data[RoomName]).GetAsync();

        Assert.IsTrue(response.Success, "Expected the dialog to open again once the server is back.");
        Assert.AreEqual("b2", room.BuildingId, "Expected the building that the dialog was given.");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task A_handle_made_outside_the_pages_must_be_made_again_inside_a_parent(bool asRouteData)
    {
        using var host = CreateRoomHost([]);
        var segment = host.Services.GetRequiredService<IRouteRegistry>().RootSegment["Building"].DataSegment!["Room"];
        var outside = segment.BuildDefaultRoute(host.Services, asRouteData ? NavigationData.Empty.Add(RoomName, "r1") : "r1");

        Assert.IsTrue(host.Root.TryResolveRoute("Building/b1/Room/r1", outside.Data, out var inside, out _), "Expected the route to be read.");
        var room = await ((NavigationEntity<Room>)inside.Route.Data[RoomName]).GetAsync();

        Assert.AreEqual("b1", room.BuildingId, "Expected the room to be looked for in the building that the route names.");
    }

    [TestMethod]
    public void An_entity_given_outside_the_pages_must_not_be_requested_inside_a_parent()
    {
        var requests = new List<string>();
        using var host = CreateRoomHost(requests);
        var segment = host.Services.GetRequiredService<IRouteRegistry>().RootSegment["Building"].DataSegment!["Room"];
        var outside = segment.BuildDefaultRoute(host.Services, new Room("b1", "r1"));

        Assert.IsTrue(host.Root.TryResolveRoute("Building/b1/Room/r1", outside.Data, out var inside, out _), "Expected the route to be read.");
        var room = (NavigationEntity<Room>)inside.Route.Data[RoomName];

        Assert.IsTrue(room.IsLoaded, "Expected the room that was given to be kept.");
        Assert.IsTrue(((IRouteBoundEntity)room).Context!.ContainsKey(Name), "Expected a reload to look in the building that the route names.");
        Assert.IsEmpty(requests, "Expected no request for a room that is at hand.");
    }

    [TestMethod]
    public void A_handle_must_not_keep_the_handle_of_a_page_beside_it()
    {
        using var host = CreateRoomHost([]);
        Assert.IsTrue(host.Root.TryResolveRoute("Building/b1/Room/r1", null, out var page, out _), "Expected the route to be read.");
        var hallSegment = host.Services.GetRequiredService<IRouteRegistry>().RootSegment["Building"].DataSegment!["Hall"];
        var data = page.Route.Data.Add("Filter", "open").Add(HallName, "h1");

        var route = hallSegment.BuildDefaultRoute(host.Services, data);
        var context = ((IRouteBoundEntity)route.Data[HallName]).Context!;

        Assert.IsFalse(context.ContainsKey(RoomName), "Expected the handle not to keep the room that was shown before it.");
        Assert.AreSame(page.Route.Data[Name], context[Name], "Expected the handle to keep the building that it is inside.");
        Assert.AreEqual("open", context["Filter"], "Expected the handle to keep a value that is of no page.");
    }

    [TestMethod]
    public async Task A_link_below_the_shown_pages_must_load_with_their_handles()
    {
        using var host = CreateRoomHost([]);
        await host.Root.NavigateRouteAsync(this, "Building/b1");
        var shown = host.Root.ActualRoute.Data[Name];

        await host.Root.NavigateToLinkAsync(this, new Uri("https://console.example.com/Building/b1/Room/r1"));
        var room = (IRouteBoundEntity)host.Root.ActualRoute.Data[RoomName];

        Assert.AreSame(shown, room.Context![Name], "Expected the loader of the room to get the building that is shown, not one of its own.");
    }

    [TestMethod]
    public void A_handle_must_not_keep_the_handle_that_it_replaces()
    {
        var map = new RoomMap([]);
        var first = map.GetOrCreateEntity(RouteOfBuilding("b1"), RoomName, "r1");

        var second = map.GetOrCreateEntity(RouteOfBuilding("b1").Add(RoomName, first), RoomName, "r2");

        Assert.IsFalse(((IRouteBoundEntity)second).Context!.ContainsKey(RoomName), "Expected the handle not to keep the one before it.");
    }

    [TestMethod]
    public async Task A_handle_must_load_with_the_data_of_the_route_it_was_made_in()
    {
        var requests = new List<string>();
        var map = new RoomMap(requests);

        var handle = map.GetOrCreateEntity(RouteOfBuilding("b1"), RoomName, "r1");
        var room = await handle.GetAsync();

        Assert.AreSequenceEqual(new[] { "b1/r1" }, requests, "Expected the room to be looked for in the building that the route names.");
        Assert.AreEqual("b1", room.BuildingId, "Expected the loader to have found the building of the route.");
    }

    [TestMethod]
    public async Task A_handle_of_an_entity_must_reload_with_the_data_of_the_route_it_was_made_in()
    {
        var requests = new List<string>();
        var map = new RoomMap(requests);
        var data = RouteOfBuilding("b2").Add(RoomName, new Room("b2", "r5"));

        var handle = map.GetOrCreateEntity(data, RoomName, "r5");
        Assert.IsTrue(handle.IsLoaded, "Expected the room that the route holds to be loaded without a request.");
        await handle.ReloadAsync();

        Assert.AreSequenceEqual(new[] { "b2/r5" }, requests, "Expected the reload to look in the building of the route.");
    }

    [TestMethod]
    public async Task LoadEntityAsync_by_name_must_pass_the_data_of_the_route()
    {
        var requests = new List<string>();
        var map = (INavigationDataMap)new RoomMap(requests);
        var data = RouteOfBuilding("b3").Add(RoomName, "r7");

        await map.LoadEntityAsync(data, RoomName);

        Assert.AreSequenceEqual(new[] { "b3/r7" }, requests, "Expected the value of the segment to be loaded inside the building of the route.");
    }

    [TestMethod]
    public async Task A_handle_of_a_task_must_reload_with_the_data_of_the_route_it_was_made_in()
    {
        var requests = new List<string>();
        var map = (INavigationDataMap)new RoomMap(requests);
        var data = RouteOfBuilding("b4");
        var room = Task.FromResult(new Room("b4", "r2"));

        var withValue = map.CreateEntity(room, "r2", data);
        var withoutValue = map.CreateEntity(room, data: data);
        await withValue.ReloadAsync();
        await withoutValue.ReloadAsync();

        Assert.AreSequenceEqual(new[] { "b4/r2", "b4/r2" }, requests, "Expected both reloads to look in the building of the route.");
    }

    [TestMethod]
    public async Task The_loader_with_data_must_load_by_the_value_when_a_map_does_not_override_it()
    {
        var map = Map;

        var building = await map.LoadEntityAsync("b9", NavigationData.Empty);

        Assert.AreEqual("b9", building.Id, "Expected a map that needs no data to load by the value.");
        Assert.AreSequenceEqual(new[] { "b9" }, server.Requests, "Expected one request for the value.");
    }

    [TestMethod]
    public void GetOrCreateEntity_must_reuse_the_handle_of_the_same_value()
    {
        var map = Map;
        var handle = map.CreateEntity("b1");

        var found = map.GetOrCreateEntity(DataWith(handle), Name, "b1");

        Assert.AreSame(handle, found, "Expected the pages of one building to share the handle, so that one reload is seen by all.");
    }

    [TestMethod]
    public void GetOrCreateEntity_must_ignore_the_case_of_the_value()
    {
        var map = Map;
        var handle = map.CreateEntity("B1");

        Assert.AreSame(handle, map.GetOrCreateEntity(DataWith(handle), Name, "b1"), "Expected an id in another case to be the same building.");
    }

    [TestMethod]
    public void GetOrCreateEntity_must_create_a_new_handle_for_another_value()
    {
        var map = Map;
        var handle = map.CreateEntity("b1");

        var found = map.GetOrCreateEntity(DataWith(handle), Name, "b2");

        Assert.AreNotSame(handle, found, "Expected another building to get its own handle.");
        Assert.AreEqual("b2", found.Primitive, "Expected the handle to be of the value that was asked for.");
        Assert.AreEqual("b1", handle.Primitive, "Expected the handle of the first building to stay as it was.");
    }

    [TestMethod]
    public void GetOrCreateEntity_must_create_a_handle_when_the_data_has_nothing_under_the_name()
    {
        var found = Map.GetOrCreateEntity(NavigationData.Empty, Name, "b1");

        Assert.AreEqual("b1", found.Primitive, "Expected a handle of the value.");
        Assert.IsFalse(found.IsLoaded, "Expected the handle not to load until somebody asks.");
        Assert.IsEmpty(server.Requests, "Expected reading a route not to cost a request.");
    }

    [TestMethod]
    public void GetOrCreateEntity_must_wrap_an_entity_of_the_same_value_in_a_loaded_handle()
    {
        var found = Map.GetOrCreateEntity(DataWith(new Building("b1", "Hall")), Name, "b1");

        Assert.IsTrue(found.IsLoaded, "Expected a handle made of an entity to be loaded.");
        Assert.IsEmpty(server.Requests, "Expected an entity that is at hand not to be requested.");
    }

    [TestMethod]
    public void GetOrCreateEntity_must_not_trust_a_task_that_has_not_succeeded()
    {
        var map = Map;
        var faulted = Task.FromException<Building>(new HttpRequestException("down"));

        var found = map.GetOrCreateEntity(DataWith(faulted), Name, "b1");

        Assert.IsFalse(found.IsLoaded, "Expected the failure not to be carried over: a handle loads again.");
    }

    [TestMethod]
    public void GetOrCreateEntity_must_refuse_a_missing_value()
    {
        var map = Map;

        var error = Assert.ThrowsExactly<ArgumentNullException>(
            () => map.GetOrCreateEntity(NavigationData.Empty, Name, null!),
            "Expected the handle of a value that is missing to be refused.");

        Assert.AreEqual("primitive", error.ParamName, "Expected the value to be named as the argument that is missing.");
    }

    [TestMethod]
    public void GetOrCreateEntity_must_refuse_missing_data()
    {
        var map = (INavigationDataMap)Map;

        var error = Assert.ThrowsExactly<ArgumentNullException>(() => map.GetOrCreateEntity(null!, Name, "b1"), "Expected missing data to be refused.");

        Assert.AreEqual("data", error.ParamName, "Expected the data to be named as the argument that is missing.");
    }

    [TestMethod]
    public void GetEntity_must_make_a_handle_of_whatever_the_data_holds()
    {
        var map = (INavigationDataMap)Map;
        var existing = Map.CreateEntity("b1");

        Assert.AreSame(existing, map.GetEntity(DataWith(existing), Name), "Expected a handle to be returned as it is.");
        Assert.IsTrue(map.GetEntity(DataWith(new Building("b2", "Hall")), Name).IsLoaded, "Expected an entity to give a loaded handle.");
        Assert.AreEqual("b3", map.GetEntity(DataWith("b3"), Name).Primitive, "Expected a text to give a handle of that value.");
        Assert.IsTrue(map.GetEntity(DataWith(Task.FromResult(new Building("b4", "Hall"))), Name).IsLoaded, "Expected a task that succeeded to give a loaded handle.");
    }

    [TestMethod]
    public void GetEntity_must_fail_for_a_missing_name_and_an_unsupported_value()
    {
        var map = (INavigationDataMap)Map;

        Assert.ThrowsExactly<KeyNotFoundException>(() => map.GetEntity(NavigationData.Empty, Name), "Expected nothing to be made of a missing name.");
        Assert.ThrowsExactly<NotSupportedException>(() => map.GetEntity(DataWith(42), Name), "Expected a value of another kind to be refused.");
    }

    [TestMethod]
    public void GetEntity_must_refuse_missing_data_and_a_task_that_has_not_succeeded()
    {
        var map = (INavigationDataMap)Map;

        Assert.ThrowsExactly<ArgumentNullException>(() => map.GetEntity(null!, Name), "Expected missing data to be refused.");
        Assert.ThrowsExactly<NotSupportedException>(() => map.GetEntity(DataWith(new TaskCompletionSource<Building>().Task), Name), "Expected a pending task to be refused: it does not know the value of its entity.");
        Assert.ThrowsExactly<NotSupportedException>(() => map.GetEntity(DataWith(Task.FromException<Building>(new HttpRequestException("down"))), Name), "Expected a failed task to be refused: it does not know the value of its entity.");
    }

    [TestMethod]
    public void CreateEntity_of_an_object_must_accept_the_kinds_a_caller_may_give()
    {
        var map = (INavigationDataMap)Map;
        var handle = Map.CreateEntity("b1");

        Assert.AreSame(handle, map.CreateEntity(handle), "Expected a handle to be returned as it is.");
        Assert.IsTrue(map.CreateEntity(new Building("b2", "Hall")).IsLoaded, "Expected an entity to give a loaded handle.");
        Assert.AreEqual("b3", map.CreateEntity("b3").Primitive, "Expected a text to give a handle of that value.");
        Assert.AreEqual("b4", map.CreateEntity(Task.FromResult(new Building("b4", "Hall")), "b4").Primitive, "Expected a task to give a handle with the value that is given.");
        Assert.AreEqual("b5", map.CreateEntity(Task.FromResult(new Building("b5", "Hall"))).Primitive, "Expected a task that succeeded to give the value of its entity.");
        Assert.ThrowsExactly<ArgumentException>(() => map.CreateEntity(new TaskCompletionSource<Building>().Task), "Expected a pending task without its value to be refused, as it cannot tell it.");
        Assert.ThrowsExactly<NotSupportedException>(() => map.CreateEntity(42), "Expected a value of another kind to be refused.");
    }

    [TestMethod]
    public void GetStringValue_must_write_a_handle_an_entity_and_a_text_as_the_value()
    {
        var map = (INavigationDataMap)Map;

        Assert.AreEqual("b1", map.GetStringValue(Map.CreateEntity("b1")), "Expected the value of a handle.");
        Assert.AreEqual("b2", map.GetStringValue(new Building("b2", "Hall")), "Expected the map to write an entity as its id.");
        Assert.AreEqual("b3", map.GetStringValue("b3"), "Expected a text to stay as it is.");
        Assert.AreEqual("b4", map.GetStringValue(DataWith(new Building("b4", "Hall")), Name), "Expected the value to be read from the data.");
    }

    [TestMethod]
    public void GetStringValue_of_an_object_must_refuse_nothing_and_a_value_of_another_kind()
    {
        var map = (INavigationDataMap)Map;

        var error = Assert.ThrowsExactly<ArgumentNullException>(() => map.GetStringValue(null!), "Expected nothing to have no value.");

        Assert.AreEqual("entity", error.ParamName, "Expected the argument to be named as the interface names it.");
        Assert.ThrowsExactly<NotSupportedException>(() => map.GetStringValue(42), "Expected a value of another kind to be refused.");
        Assert.ThrowsExactly<NotSupportedException>(() => map.GetStringValue(Task.FromResult(new Building("b1", "Hall"))), "Expected a task to be refused: it is not the entity.");
    }

    [TestMethod]
    public void GetStringValue_by_name_must_refuse_missing_data_a_missing_name_and_a_value_of_another_kind()
    {
        var map = (INavigationDataMap)Map;

        Assert.ThrowsExactly<ArgumentNullException>(() => map.GetStringValue(null!, Name), "Expected missing data to be refused.");
        Assert.ThrowsExactly<KeyNotFoundException>(() => map.GetStringValue(NavigationData.Empty, Name), "Expected a missing name to be refused.");
        Assert.ThrowsExactly<NotSupportedException>(() => map.GetStringValue(DataWith(42), Name), "Expected a value of another kind to be refused.");
    }

    [TestMethod]
    public async Task TryGetEntity_must_find_only_an_entity_that_is_at_hand()
    {
        var map = Map;
        var loaded = map.CreateEntity("b1");
        await loaded.GetAsync();
        var failed = map.CreateEntity(Task.FromException<Building>(new HttpRequestException("down")), "b2");

        Assert.IsTrue(map.TryGetEntity(DataWith(loaded), Name, out var entity), "Expected the entity of a handle that is loaded.");
        Assert.AreEqual("b1", entity!.Id, "Expected the entity of that handle.");
        Assert.IsFalse(map.TryGetEntity(DataWith(failed), Name, out _), "Expected a failed handle to have no entity.");
        Assert.IsFalse(map.TryGetEntity(DataWith(map.CreateEntity("b3")), Name, out _), "Expected a handle that did not start loading to have no entity.");
        Assert.IsTrue(map.TryGetEntity(DataWith(new Building("b4", "Hall")), Name, out _), "Expected an entity in the data to be found.");
        Assert.IsTrue(map.TryGetEntity(DataWith(Task.FromResult(new Building("b5", "Hall"))), Name, out _), "Expected the result of a task that succeeded.");
        Assert.IsFalse(map.TryGetEntity(DataWith(new TaskCompletionSource<Building>().Task), Name, out _), "Expected a pending task to have no entity, and not to be waited for.");
        Assert.IsFalse(map.TryGetEntity(DataWith("b6"), Name, out _), "Expected a text to have no entity.");
        Assert.IsFalse(map.TryGetEntity(NavigationData.Empty, Name, out _), "Expected a missing name to have no entity.");
    }

    [TestMethod]
    public async Task GetEntityTask_of_a_failed_handle_must_load_again_when_the_server_is_back()
    {
        server.IsDown = true;
        var map = Map;
        var handle = map.CreateEntity("b1");
        await Assert.ThrowsExactlyAsync<HttpRequestException>(() => map.GetEntityTask(DataWith(handle), Name), "Expected the first attempt to fail while the server is down.");
        server.IsDown = false;

        await map.GetEntityTask(DataWith(handle), Name);

        Assert.IsTrue(handle.IsLoaded, "Expected the page that asks after the recovery to get the building.");
    }

    [TestMethod]
    public async Task TryGetEntityTask_of_a_handle_must_give_the_task_of_the_entity()
    {
        var map = Map;
        var handle = map.CreateEntity("b1");

        Assert.IsTrue(map.TryGetEntityTask(DataWith(handle), Name, out Task<Building>? task), "Expected a task for a handle.");
        Assert.AreEqual("b1", (await task!).Id, "Expected the task to load the building of the handle.");
        Assert.IsFalse(map.TryGetEntityTask(DataWith("b1"), Name, out Task<Building>? _), "Expected a text to have no task: it only says what to load.");
    }

    [TestMethod]
    public async Task GetEntityTask_of_a_text_must_load_the_entity_from_the_server()
    {
        var map = (INavigationDataMap)Map;

        await map.GetEntityTask(DataWith("b7"), Name);

        Assert.AreSequenceEqual(new[] { "b7" }, server.Requests, "Expected the building to be requested by its value.");
        Assert.ThrowsExactly<KeyNotFoundException>(() => map.GetEntityTask(NavigationData.Empty, Name), "Expected a missing name to be refused.");
    }

    [TestMethod]
    public void GetEntityTask_of_an_object_must_refuse_nothing_and_a_value_of_another_kind()
    {
        var map = (INavigationDataMap)Map;

        var error = Assert.ThrowsExactly<ArgumentNullException>(() => map.GetEntityTask(null!), "Expected nothing to have no task.");

        Assert.AreEqual("obj", error.ParamName, "Expected the argument to be named as the interface names it.");
        Assert.ThrowsExactly<NotSupportedException>(() => map.GetEntityTask(42), "Expected a value of another kind to be refused.");
    }

    [TestMethod]
    public void GetEntityTask_by_name_must_refuse_missing_data_and_a_value_of_another_kind()
    {
        var map = (INavigationDataMap)Map;

        Assert.ThrowsExactly<ArgumentNullException>(() => map.GetEntityTask(null!, Name), "Expected missing data to be refused.");
        Assert.ThrowsExactly<NotSupportedException>(() => map.GetEntityTask(DataWith(42), Name), "Expected a value of another kind to be refused.");
    }

    /// <summary>A map whose entity is a string, so the text of a route is the value and not the entity.</summary>
    private sealed class HallNameMap : NavigationDataMap<string>
    {
        public override Task<string> LoadEntityAsync(string primitive) => Task.FromResult("Hall " + primitive);

        protected override string ToPrimitive(string entity) => entity["Hall ".Length..];
    }

    [TestMethod]
    public void A_map_of_strings_must_make_the_handle_of_a_loaded_entity()
    {
        var map = new HallNameMap();

        var handle = map.CreateLoadedEntity("Hall b1");

        Assert.AreEqual("b1", handle.Primitive, "Expected the value that the map writes for the entity.");
        Assert.IsTrue(handle.IsLoaded, "Expected the entity not to be loaded again.");
    }

    [TestMethod]
    public void A_loaded_entity_of_a_string_map_must_keep_the_data_of_its_route()
    {
        var map = new HallNameMap();
        var data = NavigationData.Empty.SetItem("Parent", "p1");

        var handle = map.CreateLoadedEntity("Hall b1", data);

        Assert.AreSame(data, handle.Context, "Expected the handle to belong to the route that it was made for.");
        Assert.IsTrue(handle.IsLoaded, "Expected the entity not to be loaded again.");
    }

    [TestMethod]
    public async Task A_map_of_strings_must_read_the_text_of_a_route_as_the_value()
    {
        var map = (INavigationDataMap)new HallNameMap();

        var handle = map.GetEntity(DataWith("b1"), Name);

        Assert.AreEqual("b1", handle.Primitive, "Expected the text to be the value of the entity.");
        Assert.IsFalse(handle.IsLoaded, "Expected the text not to be taken for the loaded entity.");
        Assert.IsFalse(map.TryGetEntity(DataWith("b1"), Name, out _), "Expected the text not to be found as an entity.");
        await handle.LoadAsync();
        Assert.IsTrue(handle.TryGetLoadedEntity(out var entity), "Expected the load to succeed.");
        Assert.AreEqual("Hall b1", (string)entity, "Expected the entity that the map loads from the value.");
    }

    [TestMethod]
    public void A_null_value_must_be_refused_as_unsupported()
    {
        var map = (INavigationDataMap)Map;
        var data = DataWith(null!);

        Assert.ThrowsExactly<NotSupportedException>(() => map.GetEntity(data, Name), "Expected no handle of nothing.");
        Assert.ThrowsExactly<NotSupportedException>(() => map.GetEntityTask(data, Name), "Expected no task of nothing.");
        Assert.ThrowsExactly<NotSupportedException>(() => map.GetStringValue(data, Name), "Expected no value of nothing.");
    }

    [TestMethod]
    [DataRow("b1", true)]
    [DataRow("b2", false)]
    public void A_parent_that_was_given_as_an_entity_must_be_compared_by_its_value(string buildingId, bool isShared)
    {
        using var host = CreateRoomHost([]);
        var segment = host.Services.GetRequiredService<IRouteRegistry>().RootSegment["Building"].DataSegment!["Room"];
        var given = DataWith(new Building("b1", "Hall")).Add(RoomName, "r1");
        var first = segment.BuildDefaultRoute(host.Services, given);

        Assert.IsTrue(host.Root.TryResolveRoute($"Building/{buildingId}/Room/r1", first.Data, out var second, out _), "Expected the route to be read.");

        Assert.AreEqual(isShared, ReferenceEquals(first.Data[RoomName], second.Route.Data[RoomName]), "Expected the handle to be shared only inside the same building.");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task The_loader_must_get_the_handle_of_a_parent_that_was_given_as_something_else(bool asEntity)
    {
        using var host = CreateRoomHost([]);
        var segment = host.Services.GetRequiredService<IRouteRegistry>().RootSegment["Building"].DataSegment!["Room"];
        var given = DataWith(asEntity ? new Building("b1", "Hall") : "b1").Add(RoomName, "r1");

        var route = segment.BuildDefaultRoute(host.Services, given);
        var room = await ((NavigationEntity<Room>)route.Data[RoomName]).GetAsync();

        Assert.AreEqual("b1", room.BuildingId, "Expected the loader to find the handle of the building.");
        Assert.AreSame(given[Name], route.Data[Name], "Expected the route to hold what was given.");
    }

    [TestMethod]
    public async Task A_handle_under_a_parent_whose_value_is_not_known_must_not_be_reused()
    {
        using var host = CreateRoomHost([]);
        var segment = host.Services.GetRequiredService<IRouteRegistry>().RootSegment["Building"].DataSegment!["Room"];
        var given = DataWith(new TaskCompletionSource<Building>().Task).Add(RoomName, "r1");
        var first = segment.BuildDefaultRoute(host.Services, given);

        Assert.IsTrue(host.Root.TryResolveRoute("Building/b2/Room/r1", first.Data, out var second, out _), "Expected the route to be read.");
        var room = await ((NavigationEntity<Room>)second.Route.Data[RoomName]).GetAsync();

        Assert.AreEqual("b2", room.BuildingId, "Expected the room of the building that the route names.");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task A_handle_under_a_parent_that_has_completed_since_must_get_the_handle_of_the_parent(bool isLoaded)
    {
        var requests = new List<string>();
        using var host = CreateRoomHost(requests);
        var segment = host.Services.GetRequiredService<IRouteRegistry>().RootSegment["Building"].DataSegment!["Room"];
        var building = new TaskCompletionSource<Building>();
        var given = DataWith(building.Task).Add(RoomName, isLoaded ? new Room("b1", "r1") : "r1");
        var first = segment.BuildDefaultRoute(host.Services, given);
        building.SetResult(new Building("b1", "Hall"));

        Assert.IsTrue(host.Root.TryResolveRoute("Building/b1/Room/r1", first.Data, out var second, out _), "Expected the route to be read.");
        var room = (NavigationEntity<Room>)second.Route.Data[RoomName];
        var wasLoaded = room.IsLoaded;
        await room.ReloadAsync();

        Assert.AreEqual(isLoaded, wasLoaded, "Expected a room that was given as an entity to stay loaded.");
        Assert.AreSequenceEqual(new[] { "b1/r1" }, requests, "Expected the reload to find the handle of the building.");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task A_handle_must_not_get_a_parent_that_was_made_inside_another_city(bool isCityHandle)
    {
        using var host = CreateCityHost();
        var segment = host.Services.GetRequiredService<IRouteRegistry>().RootSegment["City"].DataSegment!["Building"].DataSegment!["Room"];
        Assert.IsTrue(host.Root.TryResolveRoute("City/c1/Building/b1/Room/r1", null, out var before, out _), "Expected the route to be read.");
        var given = before.Route.Data.SetItem(CityName, isCityHandle ? new CityMap().CreateEntity("c2") : "c2");

        var route = segment.BuildDefaultRoute(host.Services, given);
        var building = (NavigationEntity<CityBuilding>)((IRouteBoundEntity)route.Data[RoomName]).Context![Name];

        Assert.AreEqual("c2", (await building.GetAsync()).CityId, "Expected the building of the room to be looked for in the city that the route names now.");
    }

    [TestMethod]
    [DataRow("c1", true, DisplayName = "a building of the same city")]
    [DataRow("c2", false, DisplayName = "a building of another city")]
    public async Task A_handle_must_be_shared_only_under_a_parent_that_was_made_inside_the_same_city(string city, bool isShared)
    {
        using var host = CreateCityHost();
        var segment = host.Services.GetRequiredService<IRouteRegistry>().RootSegment["City"].DataSegment!["Building"].DataSegment!["Room"];
        Assert.IsTrue(host.Root.TryResolveRoute("City/c1/Building/b1/Room/r1", null, out var before, out _), "Expected the route to be read.");
        Assert.IsTrue(host.Root.TryResolveRoute($"City/{city}/Building/b1", null, out var other, out _), "Expected the route to be read.");
        // Only the handle of the building tells the city
        var given = before.Route.Data.Remove(CityName).SetItem(Name, other.Route.Data[Name]);

        var route = segment.BuildDefaultRoute(host.Services, given);
        var building = (NavigationEntity<CityBuilding>)((IRouteBoundEntity)route.Data[RoomName]).Context![Name];

        Assert.AreEqual(isShared, ReferenceEquals(before.Route.Data[RoomName], route.Data[RoomName]), "Expected the handle of the room to be shared only inside the same city.");
        Assert.AreEqual(city, (await building.GetAsync()).CityId, "Expected the room to be looked for in the building of the city that the parent was made in.");
    }

    [TestMethod]
    [DataRow("b1", true, DisplayName = "a note over the same building")]
    [DataRow("b2", false, DisplayName = "a note over another building")]
    public void A_handle_inside_a_dialog_must_be_shared_only_under_a_parent_that_was_made_over_the_same_page(string buildingId, bool isShared)
    {
        using var host = CreateRoomHost([]);
        Assert.IsTrue(host.Root.TryResolveRoute("Building/b1/!Note/r1/Line/l1", null, out var before, out _), "Expected the route to be read.");
        Assert.IsTrue(host.Root.TryResolveRoute($"Building/{buildingId}/!Note/r1", null, out var other, out _), "Expected the route to be read.");
        // Only the handle of the note tells the building
        var given = NavigationData.Empty.Add("NoteInfo", other.Route.Data["NoteInfo"]).Add("LineInfo", before.Route.Data["LineInfo"]);

        Assert.IsTrue(host.Root.TryResolveRoute("!Note/r1/Line/l1", given, out var route, out _), "Expected the route to be read.");
        var line = (IRouteBoundEntity)route.Route.Data["LineInfo"];

        Assert.AreEqual(isShared, ReferenceEquals(before.Route.Data["LineInfo"], line), "Expected the handle of the line to be shared only inside the same note.");
        if (!isShared) Assert.AreSame(given["NoteInfo"], line.Context!["NoteInfo"], "Expected the line to be looked for in the note that is given.");
    }

    [TestMethod]
    public void A_loaded_text_given_outside_the_pages_must_not_be_requested_inside_a_parent()
    {
        using var host = CreateRoomHost([]);
        var segment = host.Services.GetRequiredService<IRouteRegistry>().RootSegment["Building"].DataSegment!["HallText"];
        var outside = segment.BuildDefaultRoute(host.Services, new HallNameMap().CreateLoadedEntity("Hall h1", NavigationData.Empty));

        Assert.IsTrue(host.Root.TryResolveRoute("Building/b1/HallText/h1", outside.Data, out var inside, out _), "Expected the route to be read.");
        var hall = (NavigationEntity<string>)inside.Route.Data[HallTextName];

        Assert.AreEqual("h1", hall.Primitive, "Expected the value that the route names.");
        Assert.IsTrue(hall.IsLoaded, "Expected the text that was given to be kept.");
        Assert.IsTrue(hall.Context!.ContainsKey(Name), "Expected a reload to look in the building that the route names.");
    }

    [TestMethod]
    [DataRow("EditRoom", RoomName)]
    [DataRow("Note", "NoteInfo")]
    public async Task A_handle_of_a_dialog_made_outside_the_pages_must_be_made_again_over_a_page(string dialog, string name)
    {
        using var host = CreateRoomHost([]);
        var segment = host.Services.GetRequiredService<IRouteRegistry>().RootSegment[dialog];
        var outside = segment.BuildDefaultRoute(host.Services, "r1");

        Assert.IsTrue(host.Root.TryResolveRoute($"Building/b1/!{dialog}/r1", outside.Data, out var inside, out _), "Expected the route to be read.");
        var room = await ((NavigationEntity<Room>)inside.Route.Data[name]).GetAsync();

        Assert.AreEqual("b1", room.BuildingId, "Expected the room to be looked for in the building that the dialog is opened over.");
    }

    [TestMethod]
    public void A_handle_of_a_dialog_made_outside_the_pages_must_get_the_values_of_a_page_that_does_not_show_its_entity()
    {
        using var host = CreateRoomHost([]);
        var segment = host.Services.GetRequiredService<IRouteRegistry>().RootSegment["EditRoom"];
        var outside = segment.BuildDefaultRoute(host.Services, "r1");

        Assert.IsTrue(host.Root.TryResolveRoute("Wing/w1/!EditRoom/r1", outside.Data, out var inside, out _), "Expected the route to be read.");
        var room = (IRouteBoundEntity)inside.Route.Data[RoomName];

        Assert.IsTrue(room.Context!.ContainsKey(WingName), "Expected the loader to get the wing that the dialog is opened over.");
    }

    [TestMethod]
    public void A_handle_of_a_dialog_must_get_the_values_of_a_page_that_the_route_opens_it_over_after_a_route_without_that_page()
    {
        using var host = CreateRoomHost([]);
        Assert.IsTrue(host.Root.TryResolveRoute("Building/b1/!EditRoom/r1", null, out var first, out _), "Expected the route to be read.");

        Assert.IsTrue(host.Root.TryResolveRoute("Building/b1/Hall/h1/!EditRoom/r1", first.Route.Data, out var second, out _), "Expected the route to be read.");
        var room = (IRouteBoundEntity)second.Route.Data[RoomName];

        Assert.IsTrue(room.Context!.ContainsKey(HallName), "Expected the loader to get the hall that the dialog is opened over.");
        Assert.AreNotSame(first.Route.Data[RoomName], second.Route.Data[RoomName], "Expected the handle that was made without the hall to be made again.");
    }

    [TestMethod]
    public async Task A_link_to_a_dialog_must_give_its_handle_the_building_that_is_shown_and_the_hall_that_it_is_opened_over()
    {
        using var host = CreateRoomHost([]);
        await host.Root.NavigateRouteAsync(this, "Building/b1/!EditRoom/r1");
        var building = host.Root.ActualRoute.Data[Name];

        var response = await host.Root.NavigateToLinkAsync(this, new Uri("https://console.example.com/Building/b1/Hall/h1/!EditRoom/r1"));
        var context = ((IRouteBoundEntity)host.Root.ActualRoute.Data[RoomName]).Context!;

        Assert.IsTrue(response.Success, "Expected the dialog to open.");
        Assert.AreSame(building, context[Name], "Expected the loader to get the handle of the building that the window shows, so that it is not loaded again.");
        Assert.AreSame(host.Root.ActualRoute.Data[HallName], context[HallName], "Expected the loader to get the hall that the dialog is opened over.");
        Assert.AreSequenceEqual(new[] { "b1" }, server.Requests, "Expected the building to be loaded once.");
    }

    [TestMethod]
    public void A_dialog_must_share_the_handle_of_a_page_above_the_one_that_it_is_opened_over()
    {
        using var host = CreateRoomHost([]);
        Assert.IsTrue(host.Root.TryResolveRoute("Building/b1/Room/r1", null, out var page, out _), "Expected the route to be read.");

        Assert.IsTrue(host.Root.TryResolveRoute("Building/b1/Room/r1/!EditBuilding/b1", page.Route.Data, out var dialog, out _), "Expected the route to be read.");

        Assert.AreSame(page.Route.Data[Name], dialog.Route.Data[Name], "Expected a page below the building not to make its handle unfit.");
    }

    private const string ItemName = "ItemInfo";

    [ImplicitKeys(IsEnabled = false)]
    private sealed record ItemNote(Type ItemType, string ItemId);

    /// <summary>A note is found inside an item, whose handle the loader takes from the data of the route.</summary>
    private sealed class ItemNoteMap : NavigationDataMap<ItemNote>
    {
        public override Task<ItemNote> LoadEntityAsync(string primitive)
         => throw new InvalidOperationException("A note is found inside an item, so its value alone is not enough.");

        public override Task<ItemNote> LoadEntityAsync(string primitive, INavigationData data)
        {
            var item = (INavigationEntity)data[ItemName];
            return Task.FromResult(new ItemNote(item.EntityType, item.Primitive));
        }

        protected override string ToPrimitive(ItemNote entity) => "n1";
    }

    /// <summary>
    /// Creates a host with two pages of a building that use one name for their data, each with a map of its own, and a
    /// dialog that edits the note of the item that it is opened over.
    /// </summary>
    private NavigationTestHost CreateItemHost()
     => NavigationTestHost.Create(
            (views, data, routes) =>
            {
                views.Register(new ViewMap<PageView>());
                data.Register<BuildingMap>();
                data.Register<RoomMap>();
                data.Register<ItemNoteMap>();
                routes.Register((v, d) => [
                    new NameSegment(
                        "Building",
                        v[typeof(PageView)],
                        new DataSegment(
                            Name,
                            d[typeof(Building)],
                            true,
                            new NameSegment("Annex", v[typeof(PageView)], new DataSegment(ItemName, d[typeof(Building)])),
                            new NameSegment("Room", v[typeof(PageView)], new DataSegment(ItemName, d[typeof(Room)])))),
                    new DialogSegment("EditNote", v[typeof(PageView)], new DataSegment("NoteInfo", d[typeof(ItemNote)]))
                ]);
            },
            services =>
            {
                services.AddSingleton(server);
                services.AddSingleton(new List<string>());
            });

    [TestMethod]
    [DataRow("Building/b1/Room/r1", DisplayName = "over the page of a room")]
    [DataRow("Building/b1/Annex/a1", DisplayName = "over the page of an item of another kind")]
    [DataRow("Building/b1", DisplayName = "over a page without an item")]
    public async Task A_dialog_that_is_given_an_item_must_get_its_handle_from_the_map_of_that_kind(string page)
    {
        using var host = CreateItemHost();
        await host.Root.NavigateRouteAsync(this, page);
        var given = NavigationData.Empty.Add(ItemName, new Room("b1", "r2")).Add("NoteInfo", "n1");

        var response = await host.Root.NavigateDialogSegmentAsync(this, "EditNote", given);
        var note = await ((NavigationEntity<ItemNote>)host.Root.ActualRoute.Data["NoteInfo"]).GetAsync();

        Assert.IsTrue(response.Success, "Expected the dialog to open.");
        Assert.AreEqual(new ItemNote(typeof(Room), "r2"), note, "Expected the loader to get the handle of the room that is given.");
    }

    [TestMethod]
    public async Task A_dialog_that_is_given_the_value_of_an_item_must_use_the_map_of_the_page_that_the_route_has()
    {
        using var host = CreateItemHost();
        await host.Root.NavigateRouteAsync(this, "Building/b1/Room/r1");
        var given = NavigationData.Empty.Add(ItemName, "r2").Add("NoteInfo", "n1");

        var response = await host.Root.NavigateDialogSegmentAsync(this, "EditNote", given);
        var note = await ((NavigationEntity<ItemNote>)host.Root.ActualRoute.Data["NoteInfo"]).GetAsync();

        Assert.IsTrue(response.Success, "Expected the dialog to open.");
        Assert.AreEqual(new ItemNote(typeof(Room), "r2"), note, "Expected the value to be a room, as the page shows one.");
    }

    [TestMethod]
    public async Task A_handle_of_an_item_that_is_made_again_for_a_dialog_must_keep_its_kind()
    {
        using var host = CreateItemHost();
        Assert.IsTrue(host.Root.TryResolveRoute("Building/b1/Room/r1", null, out var page, out _), "Expected the route to be read.");

        Assert.IsTrue(host.Root.TryResolveRoute("Building/b2/!EditNote/n1", page.Route.Data, out var dialog, out _), "Expected the route to be read.");
        var note = await ((NavigationEntity<ItemNote>)dialog.Route.Data["NoteInfo"]).GetAsync();

        Assert.AreEqual(new ItemNote(typeof(Room), "r1"), note, "Expected the item of the other building to stay a room.");
    }

    [TestMethod]
    [DataRow("Annex", "Room", typeof(Room), DisplayName = "a room after an item of another kind")]
    [DataRow("Room", "Annex", typeof(Building), DisplayName = "an item of another kind after a room")]
    public async Task A_handle_must_not_be_reused_under_a_parent_of_another_kind_with_the_same_value(string before, string now, Type kind)
    {
        using var host = CreateItemHost();
        Assert.IsTrue(host.Root.TryResolveRoute($"Building/b1/{before}/x/!EditNote/n1", null, out var first, out _), "Expected the route to be read.");

        Assert.IsTrue(host.Root.TryResolveRoute($"Building/b1/{now}/x/!EditNote/n1", first.Route.Data, out var second, out _), "Expected the route to be read.");
        var note = await ((NavigationEntity<ItemNote>)second.Route.Data["NoteInfo"]).GetAsync();

        Assert.AreEqual(new ItemNote(kind, "x"), note, "Expected the loader to get the handle of the item that the route names.");
    }

    [TestMethod]
    public void A_step_that_carries_its_task_must_not_lose_it_to_a_handle_of_another_kind()
    {
        using var host = CreateItemHost();
        Assert.IsTrue(host.Root.TryResolveRoute("Building/b1/Annex/x", null, out var annex, out _), "Expected the route to be read.");
        var building = host.Services.GetRequiredService<IRouteRegistry>().RootSegment["Building"].DataSegment!;
        var task = Task.FromResult(new Room("b1", "x"));
        var route = new Routing.Route().Add(building, "b1").Add(building["Room"].DataSegment!, "x", task, annex.Route.Data);

        var handles = route.WithEntityHandles(host.Services);

        Assert.AreSame(task, ((INavigationEntity)handles.Data[ItemName]).LoadTask, "Expected the room to be loaded by the task of the step.");
    }

    [TestMethod]
    public async Task A_tail_that_keeps_its_task_must_not_load_its_room_for_the_building_it_was_taken_from()
    {
        using var host = CreateItemHost();
        var building = host.Services.GetRequiredService<IRouteRegistry>().RootSegment["Building"].DataSegment!;
        var shown = new Routing.Route().Add(building, "b1").Add(building["Room"].DataSegment!, "r1", Task.FromResult(new Room("b1", "r1"))).WithEntityHandles(host.Services);
        var tail = shown.TrimHead(shown.Segments[2]);

        var joined = new Routing.Route().Add(building, "b2").Join(tail).WithEntityHandles(host.Services);
        var room = await ((NavigationEntity<Room>)joined.Data[ItemName]).GetAsync();

        Assert.AreEqual(new Room("b2", "r1"), room, "Expected the room to be loaded for the building that the tail is joined to.");
    }

    [TestMethod]
    public async Task A_tail_whose_room_was_reloaded_must_not_load_it_for_the_building_it_was_taken_from()
    {
        using var host = CreateItemHost();
        var building = host.Services.GetRequiredService<IRouteRegistry>().RootSegment["Building"].DataSegment!;
        var shown = new Routing.Route().Add(building, "b1").Add(building["Room"].DataSegment!, "r1", Task.FromResult(new Room("b1", "r1"))).WithEntityHandles(host.Services);
        await ((NavigationEntity<Room>)shown.Data[ItemName]).ReloadAsync();
        var tail = shown.TrimHead(shown.Segments[2]);

        var joined = new Routing.Route().Add(building, "b2").Join(tail).WithEntityHandles(host.Services);
        var room = await ((NavigationEntity<Room>)joined.Data[ItemName]).GetAsync();

        Assert.AreEqual(new Room("b2", "r1"), room, "Expected the room to be loaded for the building that the tail is joined to.");
    }

    [TestMethod]
    [DataRow(false, DisplayName = "the attempt of the handle")]
    [DataRow(true, DisplayName = "an attempt that a reload has replaced")]
    public async Task A_tail_that_carries_a_task_that_its_handle_started_must_not_load_its_room_for_the_building_it_was_taken_from(bool isReloaded)
    {
        using var host = CreateItemHost();
        var building = host.Services.GetRequiredService<IRouteRegistry>().RootSegment["Building"].DataSegment!;
        var read = new Routing.Route().Add(building, "b1").Add(building["Room"].DataSegment!, "r1").WithEntityHandles(host.Services);
        var handle = (NavigationEntity<Room>)read.Data[ItemName];
        // The step of a page with a view model carries the task by which the handle loads the room
        var shown = new Routing.Route().Add(building, "b1").Add(building["Room"].DataSegment!, "r1", handle.LoadTask, read.Data);
        if (isReloaded) await handle.ReloadAsync();
        var tail = shown.TrimHead(shown.Segments[2]);

        var joined = new Routing.Route().Add(building, "b2").Join(tail).WithEntityHandles(host.Services);
        var room = await ((NavigationEntity<Room>)joined.Data[ItemName]).GetAsync();

        Assert.AreEqual(new Room("b2", "r1"), room, "Expected the room to be loaded for the building that the tail is joined to.");
    }

    [TestMethod]
    public async Task A_task_that_is_supplied_for_a_step_must_win_over_an_inherited_handle_of_another_building()
    {
        using var host = CreateItemHost();
        var building = host.Services.GetRequiredService<IRouteRegistry>().RootSegment["Building"].DataSegment!;
        var shown = new Routing.Route().Add(building, "b1").Add(building["Room"].DataSegment!, "r1", Task.FromResult(new Room("b1", "r1"))).WithEntityHandles(host.Services);
        var supplied = Task.FromResult(new Room("b2", "r1"));

        var route = new Routing.Route().Add(building, "b2").Add(building["Room"].DataSegment!, "r1", supplied, shown.Data).WithEntityHandles(host.Services);
        var handle = (NavigationEntity<Room>)route.Data[ItemName];

        Assert.AreSame(supplied, handle.LoadTask, "Expected the room to be loaded by the task that was supplied for the step.");
        Assert.AreEqual(new Room("b2", "r1"), await handle.ReloadAsync(), "Expected a reload to find the room in the building of the route.");
    }

    [TestMethod]
    public void A_pending_task_of_a_step_must_be_kept_when_the_building_of_its_room_is_known_only_later()
    {
        using var host = CreateItemHost();
        var building = host.Services.GetRequiredService<IRouteRegistry>().RootSegment["Building"].DataSegment!;
        var pending = new TaskCompletionSource<Room>().Task;
        var alone = new Routing.Route().Add(building["Room"].DataSegment!, "r1", pending).WithEntityHandles(host.Services);

        var joined = new Routing.Route().Add(building, "b1").Join(alone).WithEntityHandles(host.Services);

        Assert.AreSame(pending, ((INavigationEntity)joined.Data[ItemName]).LoadTask, "Expected the task of the step to go on loading the room.");
    }

    /// <summary>Counts how many times the map of the buildings is asked for, which is once before every look at a handle.</summary>
    private sealed class CountingServices(IServiceProvider services) : IServiceProvider
    {
        public int MapRequests { get; private set; }

        public object? GetService(Type serviceType)
        {
            if (serviceType == typeof(BuildingMap)) MapRequests++;
            return services.GetService(serviceType);
        }
    }

    /// <summary>Creates the pages Level1, Level2 and so on, every one with a building inside the one before it.</summary>
    private NavigationTestHost CreateDeepHost(int depth)
     => NavigationTestHost.Create(
            (views, data, routes) =>
            {
                views.Register(new ViewMap<PageView>());
                data.Register<BuildingMap>();
                routes.Register((v, d) =>
                {
                    NameSegment[] below = [];
                    for (var level = depth; level > 0; level--)
                    {
                        var value = new DataSegment($"Level{level}Info", d[typeof(Building)], true, below);
                        below = [new NameSegment($"Level{level}", v[typeof(PageView)], value)];
                    }

                    return [.. below];
                });
            },
            services => services.AddSingleton(server));

    [TestMethod]
    public void The_looks_at_the_handles_of_a_deep_route_must_not_grow_exponentially_with_its_depth()
    {
        const int depth = 10;
        using var host = CreateDeepHost(depth);
        var path = string.Join('/', Enumerable.Range(1, depth).Select(level => $"Level{level}/b{level}"));
        Assert.IsTrue(host.Root.TryResolveRoute(path, null, out var read, out _), "Expected the route to be read.");
        var services = new CountingServices(host.Services);

        var again = read.Route.WithEntityHandles(services);

        Assert.IsTrue(read.Route.Data.All(pair => ReferenceEquals(pair.Value, again.Data[pair.Key])), "Expected the handles of an unchanged route to be kept.");
        Assert.IsLessThan(depth * depth * depth, services.MapRequests, "Expected a number of looks that is polynomial in the depth.");
    }

    /// <summary>
    /// Gives the values of the handles that a handle keeps with the data of its route, and of the ones that they keep.
    /// </summary>
    private static IEnumerable<string> Kept(INavigationEntity handle)
     => ((IRouteBoundEntity)handle).Context?.Values.OfType<INavigationEntity>().SelectMany(kept => Kept(kept).Prepend(kept.Primitive)) ?? [];

    [TestMethod]
    public void A_handle_of_a_dialog_must_not_keep_the_values_below_the_page_that_shows_its_entity()
    {
        using var host = CreateRoomHost([]);
        Assert.IsTrue(host.Root.TryResolveRoute("Building/b1/Room/r1/!EditBuilding/b2", null, out var first, out _), "Expected the route to be read.");

        Assert.IsTrue(host.Root.TryResolveRoute("Building/b2/Room/r2/!EditBuilding/b3", first.Route.Data, out var second, out _), "Expected the route to be read.");

        Assert.IsEmpty(Kept((INavigationEntity)second.Route.Data[Name]), "Expected the building of the dialog to keep no room and no building of the routes before.");
    }

    [TestMethod]
    public async Task A_dialog_requested_through_a_navigator_must_not_keep_the_values_below_the_page_that_shows_its_entity()
    {
        using var host = CreateRoomHost([]);
        await host.Root.NavigateRouteAsync(this, "Building/b1/Room/r1");

        var response = await host.Root.NavigateDialogSegmentAsync(this, "EditBuilding", "b2");

        Assert.IsTrue(response.Success, "Expected the dialog to open.");
        Assert.IsEmpty(Kept((INavigationEntity)host.Root.ActualRoute.Data[Name]), "Expected the building of the dialog to keep no room.");
    }

    [TestMethod]
    public async Task A_dialog_that_a_page_opens_while_it_is_created_must_give_its_loader_the_values_of_that_page()
    {
        using var host = CreateRoomHost([]);
        await host.Root.NavigateRouteAsync(this, "Building/b1");
        Task<NavigationResponse>? opening = null;
        // The view model of a page is created before the region records the page
        host.Plan.Hold = (navigator, request) =>
        {
            if (request.NameSegment.Name == "Building") opening = navigator.NavigateDialogSegmentAsync(this, "EditRoom", "r1").AsTask();
            return null;
        };

        await host.Root.NavigateRouteAsync(this, "Building/b2");
        var opened = await opening!;
        var room = await ((NavigationEntity<Room>)host.Root.ActualRoute.Data[RoomName]).GetAsync();

        Assert.IsTrue(opened.Success, "Expected the dialog to open.");
        Assert.AreEqual("Building/b2/!EditRoom/r1", host.Root.ActualRoute.ToPath(), "Expected the dialog over the page that opened it.");
        Assert.AreEqual("b2", room.BuildingId, "Expected the room to be looked for in the building of the page that opened the dialog.");
    }

    [TestMethod]
    public void Union_must_take_the_other_value_of_a_name_in_another_case()
    {
        var shown = DataWith(Map.CreateEntity("b1"));
        var given = NavigationData.Empty.Add(Name.ToLowerInvariant(), Map.CreateEntity("b2"));

        var union = shown.Union(given);

        Assert.HasCount(1, union, "Expected one value of one name.");
        Assert.AreSame(given[Name], union[Name], "Expected the value that is given to win.");
    }

    [TestMethod]
    public async Task A_parent_given_in_another_case_must_win_over_the_one_that_is_shown()
    {
        using var host = CreateRoomHost([]);
        Assert.IsTrue(host.Root.TryResolveRoute("Building/b1", null, out var building, out _), "Expected the route to be read.");
        await host.Root.NavigateRouteAsync(this, building.Route);
        var segment = host.Services.GetRequiredService<IRouteRegistry>().RootSegment["Building"].DataSegment!["Room"];
        var given = NavigationData.Empty.Add(Name.ToLowerInvariant(), Map.CreateEntity("b2")).Add(RoomName, "r1");

        var route = segment.BuildDefaultRoute(host.Root.LeafNavigator.ServiceProvider, given);
        var room = await ((NavigationEntity<Room>)route.Data[RoomName]).GetAsync();

        Assert.AreEqual("b2", room.BuildingId, "Expected the building that is given and not the one that is shown.");
    }

    [TestMethod]
    public void A_map_must_give_no_display_name_unless_it_names_its_entities()
    {
        INavigationDataMap map = new RoomMap(new List<string>());

        Assert.IsNull(map.GetDisplayName(new Room("b1", "r1")), "Expected no name by default, so that the title of the segment is shown.");
    }

    [TestMethod]
    public void A_map_must_give_the_display_name_of_its_entity_and_none_for_another_value()
    {
        INavigationDataMap map = Map;

        Assert.AreEqual("Sunset Tower", map.GetDisplayName(new Building("b1", "Sunset Tower")), "Expected the name that the map gives.");
        Assert.IsNull(map.GetDisplayName("b1"), "Expected no name for a value that is not an entity of the map.");
    }

    [TestMethod]
    public async Task The_handle_of_a_dialog_must_not_keep_the_building_of_a_page_that_was_left()
    {
        using var host = CreateRoomHost([], inShell: true);
        await host.Root.NavigateRouteAsync(this, "Shell/Building/b1");
        var shell = host.Root.ChildNavigator!;
        await shell.NavigateRouteAsync(this, "Wing/w1");

        await shell.NavigateRouteAsync(this, "!EditRoom/r1");
        var context = ((IRouteBoundEntity)host.Root.ActualRoute.Data[RoomName]).Context!;

        Assert.IsTrue(context.ContainsKey(WingName), "Expected the page that the dialog is opened over.");
        Assert.IsFalse(context.ContainsKey(Name), "Expected no building, whose page was left.");
    }

    [TestMethod]
    public async Task A_whole_route_below_the_shown_page_must_load_with_the_handle_of_that_page()
    {
        using var host = CreateRoomHost([]);
        await host.Root.NavigateRouteAsync(this, "Building/b1");
        var shown = host.Root.ActualRoute.Data[Name];

        await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Building/b1/Room/r1"));
        var room = (IRouteBoundEntity)host.Root.ActualRoute.Data[RoomName];

        Assert.AreSame(shown, room.Context![Name], "Expected the loader of the room to get the building that is shown.");
    }

    [TestMethod]
    public async Task A_building_that_a_route_made_by_hand_gives_to_a_dialog_must_win()
    {
        using var host = CreateRoomHost([], inShell: true);
        var shell = await OpenShellWithAnotherBuildingAsync(host);
        var given = DataWith(host.Root.Route.Data[Name]);
        var dialog = (DialogSegment)host.Services.GetRequiredService<IRouteRegistry>().RootSegment["EditRoom"];
        var route = new Routing.Route([new Routing.DialogSegmentInstance(dialog), new Routing.DataSegmentInstance(dialog.DataSegment!, "r1", null)], given);

        await shell.NavigateRouteAsync(this, route);
        var room = await ((NavigationEntity<Room>)host.Root.ActualRoute.Data[RoomName]).GetAsync();

        Assert.AreEqual("b1", room.BuildingId, "Expected the building that is given and not the one that is shown.");
    }

    [TestMethod]
    public async Task A_handle_that_was_made_before_the_tenant_was_known_must_not_be_reused_once_the_route_has_it()
    {
        using var host = CreateOfficeHost();
        var first = host.Root.ParseRoute("Office/o1");

        var second = host.Root.ParseRoute("Office/o1", first.Data.SetItem(TenantName, "t1"));
        var office = await ((NavigationEntity<Office>)second.Data[OfficeName]).GetAsync();

        Assert.AreEqual("t1", office.TenantId, "Expected the office of the tenant that the route holds.");
    }
}
