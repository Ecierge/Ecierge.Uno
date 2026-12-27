namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Tests.Doubles;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// The browser history and the real navigators together: the buttons of the browser show the pages through the
/// navigators, and what the navigators show is written to the browser.
/// </summary>
[TestClass, UnitTestCategory, NavigationTestCategory]
public class BrowserHistoryNavigationTests
{
    public TestContext TestContext { get; set; } = null!;

    private static BrowserHistorySync Start(NavigationTestHost host, FakeBrowserHistory browser)
     => new(host.Root.Journal, browser, new NavigationOptions(), new RootHistoryNavigation(host.Root), NullLogger.Instance);

    private static NavigationTestHost CreateHostWithoutDialogsInHistory(Action<IServiceCollection>? configureServices = null)
     => TestRoutes.CreateHost(new BuildingServer(), configureServices, options => options with { DialogsInHistory = false });

    private async Task<(NavigationTestHost Host, FakeNavigator Layout, FakeBrowserHistory Browser, BrowserHistorySync Sync)> OpenMenuThenAssets(FakeBrowserHistory? browser = null)
    {
        var host = TestRoutes.CreateHost(new BuildingServer());
        browser ??= new FakeBrowserHistory();
        var sync = Start(host, browser);
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var layout = (FakeNavigator)host.Root.ChildNavigator!;
        await layout.NavigateRouteAsync(this, "Assets");
        return (host, layout, browser, sync);
    }

    [TestMethod]
    public async Task Every_page_the_navigators_show_must_be_an_entry_of_the_browser_with_its_address()
    {
        var (host, _, browser, sync) = await OpenMenuThenAssets();
        using var _h = host;
        using var _s = sync;

        Assert.AreSequenceEqual(new[] { "/Building/b1/Menu", "/Building/b1/Assets" }, browser.Paths, "Expected the address bar to follow the pages.");
        Assert.AreSequenceEqual(new[] { "replace /Building/b1/Menu", "push /Building/b1/Assets" }, browser.Log, "Expected the first page to replace the entry of the load and the next to be added.");
    }

    [TestMethod]
    public async Task A_page_that_fails_halfway_must_leave_the_page_that_the_browser_returns_to()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        var browser = new FakeBrowserHistory();
        using var sync = Start(host, browser);
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        await host.Root.NavigateRouteAsync(this, "Login");
        host.Plan.Intercept = (_, request) => request.NameSegment.Name == "Menu" ? new NavigationResult("No menu") : null;

        browser.UserGoes(-1);
        await sync.HandlePopAsync(browser.TakeNextPop());
        browser.DeliverPops();

        Assert.AreEqual("Login", host.Root.ActualRoute.ToPath(), "Expected the page of the address to be shown again.");
        Assert.AreEqual("/Login", browser.Paths[browser.Index], "Expected the browser to return to it.");
        Assert.AreEqual("Login", host.Root.Journal.Current!.Path, "Expected the journal to stay.");
    }

    [TestMethod]
    public async Task A_dialog_that_closes_before_a_page_that_fails_must_leave_the_browser_at_the_page_below_the_dialog()
    {
        var (host, layout, browser, sync) = await OpenMenuThenAssets();
        using var _h = host;
        using var _s = sync;
        await layout.NavigateRouteAsync(this, "!AddAsset");
        browser.Log.Clear();
        host.Plan.Intercept = (_, request) => request.NameSegment.Name == "Menu" ? new NavigationResult("No menu") : null;

        browser.UserGoes(-2);
        await sync.HandlePopAsync(browser.TakeNextPop());
        browser.DeliverPops();

        Assert.AreSequenceEqual(new[] { "go 1" }, browser.Log, "Expected the browser to move once, from the entry of the page that failed to the entry of the page that is shown.");
        Assert.AreEqual(1, browser.Index, "Expected the browser at the page below the dialog.");
        Assert.AreEqual("Building/b1/Assets", host.Root.Journal.Current!.Path, "Expected the journal to have followed the dialog that closed.");
        Assert.AreEqual("Building/b1/Assets", host.Root.ActualRoute.ToPath(), "Expected the page below the dialog to be shown.");
    }

    [TestMethod]
    public async Task A_dialog_that_closes_before_the_page_of_an_address_fails_must_not_move_the_browser()
    {
        var browser = new FakeBrowserHistory(("/Building/b1/Details/Floors", null));
        var (host, layout, _, sync) = await OpenMenuThenAssets(browser);
        using var _h = host;
        using var _s = sync;
        await layout.NavigateRouteAsync(this, "!AddAsset");
        browser.Log.Clear();
        host.Plan.Intercept = (_, request) => request.NameSegment.Name == "Details" ? new NavigationResult("No details") : null;

        browser.UserGoes(-3);
        await sync.HandlePopAsync(browser.TakeNextPop());
        browser.DeliverPops();

        Assert.AreSequenceEqual(new[] { "replace /Building/b1/Assets" }, browser.Log, "Expected the address of the page that is shown, and no move from an entry that the application does not know.");
        Assert.AreEqual(0, browser.Index, "Expected the browser to stay where the user moved it.");
        Assert.AreEqual("Building/b1/Assets", Assert.ContainsSingle(host.Root.Journal.Entries, "Expected the history to start anew.").Path, "Expected the page below the dialog.");
    }

    [TestMethod]
    public async Task The_back_button_of_the_browser_must_show_the_previous_page_and_keep_the_building_page()
    {
        var (host, layout, browser, sync) = await OpenMenuThenAssets();
        using var _h = host;
        using var _s = sync;

        browser.UserGoes(-1);
        await sync.HandlePopAsync(browser.TakeNextPop());

        Assert.AreSequenceEqual(new[] { "Menu", "Assets", "Menu" }, layout.Requests.Select(r => r.NameSegment.Name), "Expected the previous page to be shown by the navigator of the building pages.");
        Assert.ContainsSingle(host.Root.Requests, "Expected the building page not to be created again.");
        Assert.AreEqual(0, host.Root.Journal.CurrentIndex, "Expected the journal to follow the browser.");
        Assert.HasCount(2, host.Root.Journal.Entries, "Expected going back not to add an entry.");
    }

    [TestMethod]
    public async Task The_forward_button_of_the_browser_must_show_the_page_that_back_left()
    {
        var (host, layout, browser, sync) = await OpenMenuThenAssets();
        using var _h = host;
        using var _s = sync;
        browser.UserGoes(-1);
        await sync.HandlePopAsync(browser.TakeNextPop());

        browser.UserGoes(1);
        await sync.HandlePopAsync(browser.TakeNextPop());

        Assert.AreEqual("Assets", layout.Requests[^1].NameSegment.Name, "Expected the page that was left to be shown again.");
        Assert.AreEqual(1, host.Root.Journal.CurrentIndex, "Expected the journal to follow the browser.");
    }

    [TestMethod]
    public async Task Closing_a_dialog_that_the_browser_opens_while_the_page_inside_it_loads_must_return_the_browser_to_the_page_below()
    {
        using var host = NavigationTestHost.Create((views, _, routes) =>
        {
            views.Register(new ViewMap<PageView>());
            routes.Register((v, _) => [
                new NameSegment(
                    "Login",
                    v[typeof(PageView)],
                    nested: [new DialogSegment("Edit", v[typeof(PageView)], nested: [new NameSegment("Name", v[typeof(PageView)])])])
            ]);
        });
        var browser = new FakeBrowserHistory();
        using var sync = Start(host, browser);
        await host.Root.NavigateRouteAsync(this, "Login/!Edit/Name");
        browser.UserGoes(-1);
        await sync.HandlePopAsync(browser.TakeNextPop());
        var creation = new TaskCompletionSource();
        host.Plan.Hold = (_, request) => request.NameSegment.Name == "Name" ? creation.Task : null;
        browser.UserGoes(1);
        var following = sync.HandlePopAsync(browser.TakeNextPop());

        // The innermost region is the one inside the dialog
        ((FakeDialogNavigator)host.Root.LeafNavigator.Parent!).CloseByUser();
        creation.SetResult();
        await following;
        browser.DeliverPops();

        Assert.AreEqual("/Login", browser.Paths[browser.Index], "Expected the address of the page that is shown, and not of the closed dialog.");
        Assert.AreEqual("Login", host.Root.Journal.Current!.Path, "Expected the journal at the same entry.");
    }

    [TestMethod]
    public async Task The_back_button_of_the_application_must_move_the_browser_and_not_show_the_page_twice()
    {
        var (host, layout, browser, sync) = await OpenMenuThenAssets();
        using var _h = host;
        using var _s = sync;

        await layout.GoBackAsync(this);
        await sync.HandlePopAsync(browser.TakeNextPop());

        Assert.AreEqual(0, browser.Index, "Expected the browser to follow the button of the application.");
        Assert.AreSequenceEqual(new[] { "Menu", "Assets", "Menu" }, layout.Requests.Select(r => r.NameSegment.Name), "Expected the page to be shown once, by the button, not again by the echo of the browser.");
    }

    [TestMethod]
    public async Task An_entry_from_before_the_application_must_be_opened_from_its_address_and_start_the_history_anew()
    {
        var browser = new FakeBrowserHistory(("/Building/b1/Details/Floors", null));
        var (host, layout, _, sync) = await OpenMenuThenAssets(browser);
        using var _h = host;
        using var _s = sync;

        browser.UserGoes(-2);
        await sync.HandlePopAsync(browser.TakeNextPop());

        Assert.AreEqual("Building/b1/Details/Floors", host.Root.Journal.Current!.Path, "Expected the page of the address to be opened.");
        Assert.HasCount(1, host.Root.Journal.Entries, "Expected the page of the address to be the only entry, as the browser moved over entries of unknown distance.");
        Assert.AreEqual("/Building/b1/Details/Floors", browser.Paths[browser.Index], "Expected the entry to keep its address, now with the token of the application.");
        Assert.AreEqual("Details", layout.Requests[^1].NameSegment.Name, "Expected the page of the address to be shown below the building.");
    }

    [TestMethod]
    [DataRow("Building/%21x/Menu", "!x")]
    [DataRow("Building/%21!private/Menu", "!!private")]
    [DataRow("Building/%21/Menu", "!")]
    public async Task The_address_of_a_value_that_starts_with_an_exclamation_mark_must_open_the_page_of_that_value(string route, string value)
    {
        var server = new BuildingServer();
        using var host = TestRoutes.CreateHost(server);
        var browser = new FakeBrowserHistory((BrowserHistoryUrl.Create(route, "/"), null));
        using var sync = Start(host, browser);
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");

        browser.UserGoes(-1);
        await sync.HandlePopAsync(browser.TakeNextPop());

        Assert.AreEqual(route, host.Root.Journal.Current!.Path, "Expected the address that the application wrote to open its page again.");
        Assert.AreEqual(value, server.Requests[^1], "Expected the building of the value to be loaded, with the mark, and no dialog to be looked for.");
    }

    [TestMethod]
    public async Task An_unknown_entry_of_the_page_that_is_shown_must_start_the_history_anew()
    {
        var browser = new FakeBrowserHistory(("/Building/b1/Assets", null));
        var (host, _, _, sync) = await OpenMenuThenAssets(browser);
        using var _h = host;
        using var _s = sync;

        browser.UserGoes(-2);
        await sync.HandlePopAsync(browser.TakeNextPop());

        Assert.AreEqual("Building/b1/Assets", Assert.ContainsSingle(host.Root.Journal.Entries, "Expected one entry.").Path, "Expected the page that is shown.");
        Assert.IsFalse(host.Root.Journal.CanGoBack, "Expected no entry that the browser cannot move to.");
    }

    [TestMethod]
    public async Task The_back_button_of_the_application_after_an_entry_from_before_it_must_keep_the_address_with_the_page()
    {
        var browser = new FakeBrowserHistory(("/Building/b1/Details/Floors", null));
        var (host, _, _, sync) = await OpenMenuThenAssets(browser);
        using var _h = host;
        using var _s = sync;
        browser.UserGoes(-2);
        await sync.HandlePopAsync(browser.TakeNextPop());
        var layout = (FakeNavigator)host.Root.ChildNavigator!;
        await layout.NavigateRouteAsync(this, "Assets");

        var first = await layout.GoBackAsync(this);
        browser.DeliverPops();
        var addressAfterFirst = browser.Paths[browser.Index];
        var second = await layout.GoBackAsync(this);

        Assert.IsTrue(first.Success, "Expected the page that was opened from the address to be reached.");
        Assert.AreEqual("/Building/b1/Details/Floors", addressAfterFirst, "Expected the browser to follow the button of the application.");
        Assert.IsFalse(second.Success, "Expected no entry before the page that the browser started from, instead of a page that the browser cannot follow to.");
        Assert.AreEqual("/Building/b1/Details/Floors", browser.Paths[browser.Index], "Expected the address to be that of the page that is shown.");
    }

    [TestMethod]
    public async Task The_back_button_of_the_browser_must_announce_the_change_once_with_the_journal_already_moved()
    {
        var (host, _, browser, sync) = await OpenMenuThenAssets();
        using var _h = host;
        using var _s = sync;
        var seen = new List<string?>();
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (s, e) => seen.Add(host.Root.Journal.Current?.Path);

        browser.UserGoes(-1);
        await sync.HandlePopAsync(browser.TakeNextPop());

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu" }, seen, "Expected one announcement, which finds the entry of the page that is shown.");
    }

    [TestMethod]
    public async Task The_back_button_of_the_browser_while_a_page_loads_must_give_that_navigation_up()
    {
        var (host, slow) = TestRoutes.CreateHostWithSlowBuilding();
        using var _h = host;
        var browser = new FakeBrowserHistory();
        using var sync = Start(host, browser);
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        await host.Root.NavigateRouteAsync(this, "Login");
        var pending = host.Root.NavigateRouteAsync(this, "Building/b2/Menu").AsTask();

        browser.UserGoes(-1);
        await sync.HandlePopAsync(browser.TakeNextPop());
        slow.SetResult(new Building("b2", "Hall"));
        var response = await pending;

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation that was left to be given up.");
        Assert.AreEqual("Building/b1/Menu", host.Root.ActualRoute.ToPath(), "Expected the page of the browser button to stay.");
        Assert.AreSequenceEqual(new[] { "/Building/b1/Menu", "/Login" }, browser.Paths, "Expected the page that was left not to be written to the browser.");
        Assert.AreEqual(0, browser.Index, "Expected the browser to stay where the user moved it.");
        Assert.AreEqual(0, host.Root.Journal.CurrentIndex, "Expected the journal to follow the browser.");
    }

    // The map of the building cannot be made while the address is read, or only when the handles of its page are
    // prepared, or the address names no segment at all
    [TestMethod]
    [DataRow("/Building/b1/Menu", 0)]
    [DataRow("/Building/b1/Menu", 1)]
    [DataRow("/Nowhere", 0)]
    public async Task An_address_that_cannot_be_opened_must_give_up_the_navigation_that_waits_for_its_rules(string address, int mapsToMake)
    {
        var rules = new TaskCompletionSource<bool>();
        var server = new BuildingServer();
        var mapsLeft = int.MaxValue;
        using var host = TestRoutes.CreateHost(server, services =>
        {
            services.AddSingleton<IAuthorizationService>(new GatedAuthorizationService(route => route.ToPath().StartsWith("Building/b2") ? rules.Task : null));
            services.AddTransient(_ => mapsLeft-- > 0 ? new BuildingMap(server) : throw new InvalidOperationException("The map cannot be made"));
        });
        var browser = new FakeBrowserHistory((address, null));
        using var sync = Start(host, browser);
        await host.Root.NavigateRouteAsync(this, "Login");
        var pending = host.Root.NavigateRouteAsync(this, "Building/b2/Menu").AsTask();
        mapsLeft = mapsToMake;

        browser.UserGoes(-1);
        await sync.HandlePopAsync(browser.TakeNextPop());
        mapsLeft = int.MaxValue;
        rules.SetResult(true);
        var response = await pending;
        browser.DeliverPops();

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation that the user left to be given up.");
        Assert.AreEqual("Login", host.Root.ActualRoute.ToPath(), "Expected the page that the browser returned to not to be replaced.");
        Assert.AreEqual("/Login", browser.Paths[browser.Index], "Expected the address of the page that is shown.");
    }

    [TestMethod]
    public async Task The_back_button_of_the_application_while_a_move_of_the_browser_loads_must_return_the_browser_first()
    {
        var (host, slow) = TestRoutes.CreateHostWithSlowBuilding();
        using var _h = host;
        var browser = new FakeBrowserHistory();
        using var sync = Start(host, browser);
        await host.Root.NavigateRouteAsync(this, "Login");
        // An entry whose building is not loaded yet, so that going back to it takes time
        host.Root.Journal.Record(host.Root.ParseRoute("Building/b2/Menu"), HistoryMode.Push);
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        browser.UserGoes(-1);
        var move = sync.HandlePopAsync(browser.TakeNextPop());

        var back = await host.Root.GoBackAsync(this);
        browser.DeliverPops();
        slow.SetResult(new Building("b2", "Hall"));
        await move;

        Assert.IsTrue(back.Success, "Expected the move of the application to show its page.");
        Assert.AreEqual("Login", host.Root.ActualRoute.ToPath(), "Expected the page before the one that the browser went to.");
        Assert.AreEqual(0, host.Root.Journal.CurrentIndex, "Expected the journal at the page that is shown.");
        Assert.AreEqual(0, browser.Index, "Expected the browser to return and then follow the move of the application.");
    }

    [TestMethod]
    [DataRow(true, DisplayName = "the browser goes back to an entry of the application")]
    [DataRow(false, DisplayName = "the browser goes back to an address from before the application")]
    public void A_page_that_the_application_opens_while_a_page_of_the_browser_loads_must_stay(bool isKnown)
    {
        var loads = new Dictionary<string, TaskCompletionSource<Building>> { ["b1"] = new(), ["b2"] = new() };
        using var host = TestRoutes.CreateHost(new BuildingServer { Answer = id => loads[id].Task });
        var browser = isKnown ? new FakeBrowserHistory() : new FakeBrowserHistory(("/Building/b1/Menu", null));
        using var sync = Start(host, browser);
        var thread = new QueuedSynchronizationContext();
        void RunAll()
        {
            while (thread.TryRunNext(TimeSpan.FromMilliseconds(200), TestContext.CancellationToken)) { }
        }

        // An entry whose building is not loaded yet, so that going back to it takes time
        if (isKnown) thread.Run(() => host.Root.Journal.Record(host.Root.ParseRoute("Building/b1/Menu"), HistoryMode.Push));
        thread.Run(() => _ = host.Root.NavigateRouteAsync(this, "Login").AsTask());
        RunAll();
        browser.UserGoes(-1);
        thread.Run(browser.DeliverPops);
        Task<NavigationResponse>? opened = null;

        thread.Run(() => opened = host.Root.NavigateRouteAsync(this, "Building/b2/Menu").AsTask());
        RunAll();
        thread.Run(() => loads["b2"].SetResult(new Building("b2", "Hall")));
        RunAll();
        thread.Run(browser.DeliverPops);
        RunAll();

        Assert.IsNotNull(opened, "Expected the page to be asked for.");
        Assert.IsTrue(opened.IsCompletedSuccessfully && opened.Result.Success, "Expected the page that the user opened last not to be given up.");
        Assert.AreEqual("Building/b2/Menu", host.Root.ActualRoute.ToPath(), "Expected the page that the user opened last to stay.");
        Assert.AreEqual("/Building/b2/Menu", browser.Paths[browser.Index], "Expected the address of that page.");
        Assert.AreEqual("Building/b2/Menu", host.Root.Journal.Current!.Path, "Expected the journal at that page.");
        Assert.AreSequenceEqual(
            isKnown ? new[] { "/Building/b1/Menu", "/Login", "/Building/b2/Menu" } : new[] { "/Login", "/Building/b2/Menu" },
            browser.Paths,
            "Expected the page to come after the one that it was opened from.");
        Assert.AreSequenceEqual(browser.Paths, host.Root.Journal.Entries.Select(entry => "/" + entry.Path), "Expected the journal to have the same entries.");
        Assert.IsEmpty(thread.Unhandled, "Expected no exception that nobody catches.");
    }

    [TestMethod]
    public async Task The_back_button_of_the_application_while_an_unknown_address_loads_must_start_the_history_anew()
    {
        var (host, slow) = TestRoutes.CreateHostWithSlowBuilding();
        using var _h = host;
        var browser = new FakeBrowserHistory(("/Building/b2/Menu", null));
        using var sync = Start(host, browser);
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        await host.Root.NavigateRouteAsync(this, "Login");
        browser.UserGoes(-2);
        var move = sync.HandlePopAsync(browser.TakeNextPop());

        var back = await host.Root.GoBackAsync(this);
        browser.DeliverPops();
        slow.SetResult(new Building("b2", "Hall"));
        await move;

        Assert.IsTrue(back.Success, "Expected the move of the application to show its page.");
        Assert.AreSequenceEqual(new[] { "Login", "Building/b1/Menu" }, host.Root.Journal.Entries.Select(entry => entry.Path), "Expected the history to start anew from the page that was shown, with the page of the move after it.");
        Assert.AreSequenceEqual(new[] { "/Login", "/Building/b1/Menu" }, browser.Paths, "Expected the browser to hold the same pages from the unknown entry on.");
        Assert.AreEqual(1, browser.Index, "Expected the browser at the page that is shown.");
    }

    [TestMethod]
    public async Task A_dialog_must_be_in_the_address_and_the_back_button_of_the_browser_must_close_it()
    {
        var (host, layout, browser, sync) = await OpenMenuThenAssets();
        using var _h = host;
        using var _s = sync;
        await layout.NavigateRouteAsync(this, "!AddAsset");
        var dialog = (FakeDialogNavigator)host.Root.LeafNavigator;

        Assert.AreEqual("/Building/b1/Assets/!AddAsset", browser.Paths[browser.Index], "Expected the dialog to be part of the address.");

        browser.UserGoes(-1);
        await sync.HandlePopAsync(browser.TakeNextPop());

        Assert.AreEqual(1, dialog.CloseCount, "Expected the back button of the browser to close the dialog.");
        Assert.AreEqual("Building/b1/Assets", host.Root.Journal.Current!.Path, "Expected the page below the dialog to be the current entry.");
    }

    [TestMethod]
    public async Task A_start_at_the_address_of_a_dialog_must_give_the_page_below_it_an_entry_of_its_own()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        var browser = new FakeBrowserHistory();
        using var sync = Start(host, browser);

        await host.Root.NavigateRouteAsync(this, "Building/b1/Assets/!AddAsset");
        var dialog = (FakeDialogNavigator)host.Root.LeafNavigator;
        browser.UserGoes(-1);
        await sync.HandlePopAsync(browser.TakeNextPop());

        Assert.AreSequenceEqual(new[] { "replace /Building/b1/Assets", "push /Building/b1/Assets/!AddAsset" }, browser.Log, "Expected the page in the entry of the load, and the dialog after it.");
        Assert.AreEqual(1, dialog.CloseCount, "Expected the back button of the browser to close the dialog, not to leave the application.");
        Assert.AreEqual("Building/b1/Assets", host.Root.ActualRoute.ToPath(), "Expected the page below the dialog to stay.");
    }

    [TestMethod]
    public async Task An_address_that_names_no_page_while_a_dialog_is_open_must_keep_the_page_below_the_dialog()
    {
        var browser = new FakeBrowserHistory(("/Nowhere", null));
        var (host, layout, _, sync) = await OpenMenuThenAssets(browser);
        using var _h = host;
        using var _s = sync;
        await layout.NavigateRouteAsync(this, "!AddAsset");

        browser.UserGoes(-3);
        await sync.HandlePopAsync(browser.TakeNextPop());

        Assert.AreSequenceEqual(new[] { "/Building/b1/Assets", "/Building/b1/Assets/!AddAsset" }, browser.Paths, "Expected the history to start anew with the page and the dialog over it.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Assets", "Building/b1/Assets/!AddAsset" }, host.Root.Journal.Entries.Select(entry => entry.Path), "Expected the journal to have the same entries.");
        Assert.AreEqual("Building/b1/Assets/!AddAsset", host.Root.ActualRoute.ToPath(), "Expected the dialog to stay open.");
    }

    [TestMethod]
    public async Task The_address_of_a_page_that_could_not_be_opened_must_stay_so_that_a_reload_opens_it_again()
    {
        var server = new BuildingServer { IsDown = true };
        using var host = TestRoutes.CreateHost(server);
        var browser = new FakeBrowserHistory();
        using var sync = Start(host, browser);
        await host.Root.NavigateRouteAsync(this, "Login");
        host.Root.Journal.Clear();

        var response = await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var addressAfterFailure = browser.Paths[browser.Index];
        var shownAfterFailure = host.Root.Journal.Current!.Path;
        server.IsDown = false;
        var retried = await ((NavigationFailedResponse)response).Retry!();

        Assert.AreEqual("Building/b1", shownAfterFailure, "Expected the entry of the page that is shown.");
        Assert.AreEqual("/Building/b1/Menu", addressAfterFailure, "Expected the address of the page that was asked for.");
        Assert.IsTrue(retried.Success, "Expected the page once the server is back.");
        Assert.AreSequenceEqual(new[] { "/Building/b1/Menu" }, browser.Paths, "Expected the page in the only entry of the browser.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Menu" }, host.Root.Journal.Entries.Select(entry => entry.Path), "Expected the page in the only entry of the application.");
    }

    [TestMethod]
    public async Task A_page_that_is_opened_after_a_failed_one_must_leave_the_address_of_that_one_in_its_entry()
    {
        var server = new BuildingServer();
        using var host = TestRoutes.CreateHost(server);
        var browser = new FakeBrowserHistory();
        using var sync = Start(host, browser);
        await host.Root.NavigateRouteAsync(this, "Login");
        server.IsDown = true;
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");

        await host.Root.NavigateRouteAsync(this, "Login");
        browser.UserGoes(-1);
        await sync.HandlePopAsync(browser.TakeNextPop());

        Assert.AreSequenceEqual(new[] { "/Login", "/Building/b1/Menu", "/Login" }, browser.Paths, "Expected the address of the page that was asked for between the others.");
        Assert.AreEqual("Building/b1", host.Root.ActualRoute.ToPath(), "Expected Back to show what the entry had.");
        Assert.AreEqual(1, host.Root.Journal.CurrentIndex, "Expected the history of the application to follow the browser.");
    }

    [TestMethod]
    [DataRow("/Nowhere")]
    [DataRow("/")]
    public async Task An_address_that_names_no_page_must_keep_a_dialog_that_the_history_does_not_have(string address)
    {
        using var host = CreateHostWithoutDialogsInHistory();
        var browser = new FakeBrowserHistory((address, null));
        using var sync = Start(host, browser);
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        await host.Root.ChildNavigator!.NavigateRouteAsync(this, "!AddAsset");
        var dialog = (FakeDialogNavigator)host.Root.LeafNavigator;

        browser.UserGoes(-1);
        await sync.HandlePopAsync(browser.TakeNextPop());

        Assert.IsTrue(dialog.IsOpen, "Expected the dialog to stay with what the user has typed into it, because nothing changed.");
        Assert.AreEqual("Building/b1/Menu/!AddAsset", host.Root.ActualRoute.ToPath(), "Expected the dialog to remain a part of what is shown.");
        Assert.AreEqual("/Building/b1/Menu", browser.Paths[browser.Index], "Expected the address of the page under the dialog.");
    }

    [TestMethod]
    [DataRow(false, DisplayName = "the rules refuse the page")]
    [DataRow(true, DisplayName = "the dialog refuses to close")]
    public async Task A_page_of_the_browser_that_changes_nothing_must_keep_a_dialog_that_the_history_does_not_have(bool isHeldByDialog)
    {
        var isSignedIn = false;
        using var host = CreateHostWithoutDialogsInHistory(services =>
        {
            services.RemoveAll<IAuthorizationService>();
            services.AddSingleton<IAuthorizationService>(new PredicateAuthorizationService(route => isHeldByDialog || !isSignedIn || route.ToPath() != "Login"));
        });
        var browser = new FakeBrowserHistory();
        using var sync = Start(host, browser);
        await host.Root.NavigateRouteAsync(this, "Login");
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        await host.Root.ChildNavigator!.NavigateRouteAsync(this, "!AddAsset");
        var dialog = (FakeDialogNavigator)host.Root.LeafNavigator;
        dialog.RefusesToClose = isHeldByDialog;
        isSignedIn = true;

        browser.UserGoes(-1);
        await sync.HandlePopAsync(browser.TakeNextPop());
        browser.DeliverPops();

        Assert.IsTrue(dialog.IsOpen, "Expected the dialog to stay, as when the application goes back.");
        Assert.AreEqual(isHeldByDialog ? 1 : 0, dialog.AskedToCloseCount, "Expected the dialog not to be asked to close again for the page that it is over.");
        Assert.AreEqual("Building/b1/Menu/!AddAsset", host.Root.ActualRoute.ToPath(), "Expected the dialog to remain a part of what is shown.");
        Assert.AreEqual(1, browser.Index, "Expected the browser to return to the page under the dialog.");
        Assert.AreEqual(1, host.Root.Journal.CurrentIndex, "Expected the history to stay at that page.");
    }

    [TestMethod]
    public async Task A_dialog_that_an_address_opens_before_it_fails_must_not_stay_over_the_page()
    {
        using var host = NavigationTestHost.Create(
            (views, _, routes) =>
            {
                views.Register(new ViewMap<PageView>());
                routes.Register((v, _) => [
                    new NameSegment("Home", v[typeof(PageView)]),
                    new DialogSegment("Wizard", v[typeof(PageView)], nested: [new NameSegment("Step", v[typeof(PageView)])])
                ]);
            },
            configureOptions: options => options with { DialogsInHistory = false });
        FakeDialogNavigator? dialog = null;
        host.Plan.Intercept = (navigator, request) =>
        {
            if (request.NameSegment.Name != "Step") return null;

            dialog = (FakeDialogNavigator?)navigator.Parent;
            return new NavigationResult("No step");
        };
        var browser = new FakeBrowserHistory(("/Home/!Wizard/Step", null));
        using var sync = Start(host, browser);
        await host.Root.NavigateRouteAsync(this, "Home");

        browser.UserGoes(-1);
        await sync.HandlePopAsync(browser.TakeNextPop());

        Assert.IsNotNull(dialog, "Expected the address to open its dialog before it failed.");
        Assert.IsFalse(dialog.IsOpen, "Expected a dialog that the address opened to be closed again.");
        Assert.AreEqual("Home", host.Root.ActualRoute.ToPath(), "Expected only the page that the history has.");
    }

    [TestMethod]
    [DataRow("/Nowhere", DisplayName = "no such page")]
    [DataRow("/", DisplayName = "the root of the site")]
    [DataRow("/Login//Menu", DisplayName = "a missing value")]
    public async Task An_address_that_names_no_page_must_be_announced_as_a_failed_change(string address)
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        var browser = new FakeBrowserHistory((address + "?code=secret", null));
        using var sync = Start(host, browser);
        await host.Root.NavigateRouteAsync(this, "Login");
        var responses = new List<NavigationResponse?>();
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (_, e) => responses.Add(e.Response);

        browser.UserGoes(-1);
        await sync.HandlePopAsync(browser.TakeNextPop());

        var response = Assert.ContainsSingle(responses, "Expected one announcement.");
        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected a listener to learn that the address was not opened.");
        Assert.DoesNotContain("secret", Assert.ContainsSingle(failed.Errors, "Expected the reason."), "Expected the reason to name the address without what can hold a secret.");
        Assert.AreEqual("Login", failed.Route.ToPath(), "Expected the route of the page that stays.");
    }

    [TestMethod]
    public async Task The_back_button_of_the_application_must_show_the_page_when_the_browser_refuses_to_move()
    {
        var (host, layout, browser, sync) = await OpenMenuThenAssets();
        using var _h = host;
        using var _s = sync;
        browser.RefusesMoves = true;
        var announced = new List<string>();
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (_, _) => announced.Add(host.Root.Journal.Current!.Path);

        var back = await layout.GoBackAsync(this);
        await layout.NavigateRouteAsync(this, "Assets");

        Assert.IsTrue(back.Success, "Expected the page to be shown whatever the browser does.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Menu", "Building/b1/Assets" }, announced, "Expected each page to be announced once, with the history at it.");
        Assert.AreSequenceEqual(new[] { "/Building/b1/Menu", "/Building/b1/Menu", "/Building/b1/Assets" }, browser.Paths, "Expected both pages to get their addresses at once.");
        Assert.AreEqual(2, browser.Index, "Expected the browser at the page that is shown.");
    }
}
