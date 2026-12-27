namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Tests.Doubles;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

/// <summary>
/// Dialogs and the history. By default an open dialog is an entry of the history, so going back closes it; with
/// <see cref="NavigationOptions.DialogsInHistory"/> off the history holds the page below the dialog.
/// </summary>
[TestClass, UnitTestCategory, NavigationTestCategory]
public class NavigationDialogTests
{
    private static string[] Paths(NavigationTestHost host) => host.Root.Journal.Entries.Select(e => e.Path).ToArray();

    private static FakeDialogNavigator Dialog(NavigationTestHost host)
    {
        Navigator? current = host.Root;
        while (current is not null and not FakeDialogNavigator) current = current.ChildNavigator;
        var dialog = current as FakeDialogNavigator;
        Assert.IsNotNull(dialog, "Expected a dialog over the page.");
        return dialog;
    }

    /// <summary>Gets the names of the dialogs that are on the screen, also those that are not in the route.</summary>
    private static string[] OpenDialogs(NavigationTestHost host)
     => host.Plan.Alive.OfType<FakeDialogNavigator>().Where(dialog => dialog.IsOpen).Select(dialog => dialog.Region.Segment.Name).ToArray();

    /// <summary>Opens the menu of building b1 and then the dialog AddAsset over it.</summary>
    private static async Task<(NavigationTestHost Host, FakeNavigator Layout)> OpenMenuWithDialog(bool dialogsInHistory)
    {
        var host = TestRoutes.CreateHost(
            new BuildingServer(),
            configureOptions: options => options with { DialogsInHistory = dialogsInHistory });
        await host.Root.NavigateRouteAsync(typeof(NavigationDialogTests), "Building/b1/Menu");
        var layout = (FakeNavigator)host.Root.ChildNavigator!;
        var response = await layout.NavigateRouteAsync(typeof(NavigationDialogTests), "!AddAsset");
        Assert.IsTrue(response.Success, "Expected the dialog to open.");
        return (host, layout);
    }

    /// <summary>
    /// Registers the page Login with the dialogs Confirm and Edit, which has a page Name inside, and the page Other.
    /// </summary>
    private static void RegisterPageWithDialogs(IViewRegistryBuilder views, INavigationDataRegistryBuilder data, IRouteRegistryBuilder routes)
    {
        views.Register(new ViewMap<PageView>());
        routes.Register((v, _) => [
            new NameSegment(
                "Login",
                v[typeof(PageView)],
                nested: [
                    new DialogSegment("Confirm", v[typeof(PageView)]),
                    new DialogSegment("Edit", v[typeof(PageView)], nested: [new NameSegment("Name", v[typeof(PageView)])])
                ]),
            new NameSegment("Other", v[typeof(PageView)])
        ]);
    }

    [TestMethod]
    public async Task A_region_inside_a_dialog_whose_control_shows_an_item_of_another_dialog_must_keep_its_route()
    {
        using var host = NavigationTestHost.Create(RegisterPageWithDialogs);
        await host.Root.NavigateRouteAsync(this, "Login/!Edit");
        var region = host.Root.LeafNavigator;
        var confirm = host.Root.Region.Segment.Nested.Single(page => page.Name == "Login").Nested.Single(page => page.Name == "Confirm");

        var isRestored = region.TryRestoreShown(confirm);

        Assert.IsFalse(isRestored, "Expected no second dialog in the route.");
        Assert.AreEqual("Login/!Edit", region.Route.ToPath(), "Expected the route of the region to stay.");
    }

    [TestMethod]
    public async Task Closing_a_dialog_must_not_move_back_to_a_page_whose_name_differs_only_in_case()
    {
        using var host = NavigationTestHost.Create((views, _, routes) =>
        {
            views.Register(new ViewMap<PageView>());
            routes.Register((v, _) => [
                new NameSegment("login", v[typeof(PageView)]),
                new NameSegment("Login", v[typeof(PageView)], nested: [new DialogSegment("Confirm", v[typeof(PageView)])])
            ]);
        });
        await host.Root.NavigateRouteAsync(this, "login");
        await host.Root.NavigateRouteAsync(this, "Login/!Confirm");

        Dialog(host).CloseByUser();

        Assert.AreSequenceEqual(new[] { "login", "Login", "Login/!Confirm" }, Paths(host), "Expected the page under the dialog to have an entry of its own, which is not the page before it.");
        Assert.AreEqual(1, host.Root.Journal.CurrentIndex, "Expected the page under the dialog to be current.");
    }

    /// <summary>
    /// Opens the page Login with the dialog Confirm over it, and opens a dialog whenever one is closed.
    /// </summary>
    /// <param name="next">
    /// Gives the route of the dialog that opens after the given number of closed ones, or <see langword="null"/> for none.
    /// </param>
    private static async Task<NavigationTestHost> OpenDialogThatOthersFollowAsync(Func<int, string?> next)
    {
        var host = NavigationTestHost.Create(RegisterPageWithDialogs);
        await host.Root.NavigateRouteAsync(typeof(NavigationDialogTests), "Login");
        var page = host.Root.ChildNavigator!;
        await page.NavigateRouteAsync(typeof(NavigationDialogTests), "!Confirm");
        var closed = 0;
        page.ChildNavigatorChanged += (_, e) =>
        {
            if (e.NewNavigator is null && next(++closed) is { } route) page.NavigateRouteAsync(typeof(NavigationDialogTests), route).AsTask().GetAwaiter().GetResult();
        };
        return host;
    }

    [TestMethod]
    public async Task A_dialog_that_opens_when_another_one_closes_for_a_new_page_must_be_closed_too()
    {
        using var host = await OpenDialogThatOthersFollowAsync(closed => closed == 1 ? "!Edit/Name" : null);

        var response = await host.Root.NavigateRouteAsync(this, "Other");

        Assert.IsTrue(response.Success, "Expected the new page to be shown.");
        Assert.IsEmpty(OpenDialogs(host), "Expected no dialog of the page before on the screen.");
        Assert.AreEqual("Other", host.Root.ActualRoute.ToPath(), "Expected the new page alone.");
        Assert.AreEqual("Other", host.Root.Journal.Current!.Path, "Expected the history to have the new page alone.");
    }

    [TestMethod]
    public async Task A_dialog_that_opens_while_a_move_that_was_left_closes_another_one_must_stay()
    {
        using var host = NavigationTestHost.Create(RegisterPageWithDialogs);
        await host.Root.NavigateRouteAsync(this, "Login/!Edit");
        await host.Root.NavigateRouteAsync(this, "Other");
        await host.Root.NavigateRouteAsync(this, "Login/!Confirm");
        // Both navigations close the dialog, and going back hears first that it is closed
        var closing = new TaskCompletionSource();
        var closingForBack = new TaskCompletionSource();
        Dialog(host).Closing = closing.Task;
        var leaving = host.Root.NavigateRouteAsync(this, "Other").AsTask();
        Dialog(host).Closing = closingForBack.Task;
        var goingBack = host.Root.GoAsync(this, -3).AsTask();

        closingForBack.SetResult();
        var back = await goingBack;
        closing.SetResult();
        var response = await leaving;

        Assert.IsTrue(back.Success, "Expected going back to open the dialog of the entry.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the earlier move to be given up.");
        Assert.AreSequenceEqual(new[] { "Edit" }, OpenDialogs(host), "Expected the dialog of the entry to stay on the screen.");
        Assert.AreEqual("Login/!Edit", host.Root.ActualRoute.ToPath(), "Expected the dialog of the entry over its page.");
    }

    [TestMethod]
    public async Task A_dialog_that_opens_again_whenever_it_is_closed_must_keep_its_page()
    {
        using var host = await OpenDialogThatOthersFollowAsync(closed => closed < 10 ? "!Confirm" : null);

        var response = await host.Root.NavigateRouteAsync(this, "Other");

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the new page not to be shown under the dialog.");
        Assert.AreSequenceEqual(new[] { "The dialog 'Confirm' was opened again when it closed" }, failed.Errors, "Expected the reason.");
        Assert.AreSequenceEqual(new[] { "Confirm" }, OpenDialogs(host), "Expected the dialog on the screen.");
        Assert.AreEqual("Login/!Confirm", host.Root.ActualRoute.ToPath(), "Expected the dialog over its page.");
        Assert.AreEqual("Login/!Confirm", host.Root.Journal.Current!.Path, "Expected the history to have them.");
    }

    [TestMethod]
    public async Task A_dialog_that_was_not_loaded_must_be_closed_and_shown_when_the_navigation_is_repeated()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(typeof(NavigationDialogTests), "Building/b1/Menu");
        var layout = (FakeNavigator)host.Root.ChildNavigator!;
        host.Plan.NeverLoads = segment => segment.Name == "AddAsset";
        var failed = await layout.NavigateRouteAsync(typeof(NavigationDialogTests), "!AddAsset") as NavigationFailedResponse;
        Assert.IsNotNull(failed?.Retry, "Expected the navigation to fail and to offer a repeat.");
        Assert.IsNotInstanceOfType<FakeDialogNavigator>(host.Root.LeafNavigator, "Expected the dialog that was not loaded to be closed.");
        host.Plan.NeverLoads = _ => false;

        var response = await failed.Retry();

        Assert.IsTrue(response.Success, "Expected the repeated navigation to succeed.");
        Assert.IsTrue(Dialog(host).IsOpen, "Expected the dialog to be shown again.");
    }

    private sealed class ScopedProbe : IDisposable
    {
        public bool IsDisposed { get; private set; }

        public void Dispose() => IsDisposed = true;
    }

    private sealed class ProbeModel(ScopedProbe probe)
    {
        public ScopedProbe Probe { get; } = probe;
    }

    [TestMethod]
    public async Task A_dialog_that_was_not_loaded_must_dispose_the_services_of_its_scope()
    {
        var time = new FakeTimeProvider();
        using var host = NavigationTestHost.Create(
            (views, _, routes) =>
            {
                views.Register(new ViewMap<PageView, ProbeModel>());
                routes.Register((v, _) => [new NameSegment("Login", v[typeof(PageView)], nested: [new DialogSegment("Edit", v[typeof(PageView)])])]);
            },
            services => services.AddScoped<ScopedProbe>().AddSingleton<TimeProvider>(time));
        await host.Root.NavigateRouteAsync(this, "Login");
        host.Plan.NeverLoads = segment => segment.Name == "Edit";

        var response = await host.Root.NavigateRouteAsync(this, "Login/!Edit");
        var dialog = host.Plan.Alive.OfType<FakeDialogNavigator>().Single();
        var model = dialog.ViewModel as ProbeModel;
        // A scope waits a while before it disposes its services
        time.Advance(TimeSpan.FromSeconds(30));

        Assert.IsFalse(response.Success, "Expected the dialog that was not loaded to fail.");
        Assert.IsFalse(dialog.IsOpen, "Expected the dialog that was not loaded to be closed.");
        Assert.IsNotNull(model, "Expected the view model of the dialog.");
        Assert.IsTrue(model.Probe.IsDisposed, "Expected the services of the dialog to be disposed: its view was never loaded, so no unloading of the view disposes them.");
    }

    [TestMethod]
    public async Task A_dialog_that_is_closed_before_its_view_fails_to_load_must_not_be_opened_again()
    {
        using var host = NavigationTestHost.Create(RegisterPageWithDialogs);
        await host.Root.NavigateRouteAsync(this, "Login");
        var isClosed = false;
        host.Plan.NeverLoads = segment =>
        {
            if (segment.Name != "Confirm") return false;
            if (!isClosed) Dialog(host).CloseByUser();
            isClosed = true;
            return true;
        };

        await host.Root.NavigateRouteAsync(this, "!Confirm");

        Assert.IsTrue(isClosed, "Expected the dialog to be open before.");
        Assert.HasCount(1, host.Plan.Alive.OfType<FakeDialogNavigator>(), "Expected the dialog to be opened once.");
        Assert.AreEqual("Login", host.Root.ActualRoute.ToPath(), "Expected the page below the dialog.");
    }

    [TestMethod]
    public async Task A_dialog_must_be_an_entry_of_the_history_by_default()
    {
        var (host, _) = await OpenMenuWithDialog(true);
        using var _ = host;

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu", "Building/b1/Menu/!AddAsset" }, Paths(host), "Expected the open dialog to be a step of the history.");
        Assert.IsTrue(Dialog(host).IsOpen, "Expected the dialog to be open.");
    }

    [TestMethod]
    public async Task A_bare_clear_qualifier_must_clear_the_history_when_no_page_is_shown()
    {
        using var host = NavigationTestHost.Create((views, _, routes) =>
        {
            views.Register(new ViewMap<PageView>());
            routes.Register((v, _) => [new DialogSegment("Welcome", v[typeof(PageView)]), new DialogSegment("News", v[typeof(PageView)])]);
        });
        await host.Root.NavigateRouteAsync(this, "!Welcome");
        await host.Root.NavigateToAsync(this, host.Root.ParseRoute("!News"));
        await host.Root.GoBackAsync(this);
        Dialog(host).CloseByUser();

        var response = await host.Root.NavigateRouteAsync(this, "-/");

        Assert.IsTrue(response.Success, "Expected the history to be cleared.");
        Assert.IsEmpty(Paths(host), "Expected no entry, as no page is shown.");
        Assert.IsFalse(host.Root.Journal.CanGoForward, "Expected no way forward to the dialogs.");
    }

    [TestMethod]
    public async Task Going_back_must_close_a_dialog_that_is_an_entry_and_keep_the_page_below()
    {
        var (host, layout) = await OpenMenuWithDialog(true);
        using var _ = host;
        var dialog = Dialog(host);
        var pagesBefore = layout.Requests.Count;

        var response = await layout.GoBackAsync(this);

        Assert.IsTrue(response.Success, "Expected going back to succeed.");
        Assert.AreEqual(1, dialog.CloseCount, "Expected the dialog to be closed once.");
        Assert.HasCount(pagesBefore, layout.Requests, "Expected the page below the dialog, which is right, not to be created again.");
        Assert.AreEqual(0, host.Root.Journal.CurrentIndex, "Expected the position to move to the page.");
        Assert.AreSame(layout, host.Root.LeafNavigator, "Expected the page to be the innermost region again.");
    }

    [TestMethod]
    [DataRow(false, DisplayName = "going back")]
    [DataRow(true, DisplayName = "going to a route of another page")]
    public async Task A_dialog_that_refuses_to_close_must_stay_with_its_page_and_its_entry(bool isToAnotherPage)
    {
        var (host, layout) = await OpenMenuWithDialog(true);
        using var _ = host;
        var dialog = Dialog(host);
        dialog.RefusesToClose = true;
        var paths = Paths(host);
        var pagesBefore = layout.Requests.Count;

        var response = isToAnotherPage
            ? await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Building/b1/Assets"))
            : await host.Root.GoBackAsync(this);

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the navigation not to happen.");
        Assert.AreEqual("The dialog 'AddAsset' did not close", Assert.ContainsSingle(failed.Errors!), "Expected the reason.");
        Assert.AreSame(dialog, host.Root.LeafNavigator, "Expected the dialog to stay over its page.");
        Assert.HasCount(pagesBefore, layout.Requests, "Expected the page below the dialog to stay.");
        Assert.AreSequenceEqual(paths, Paths(host), "Expected the history not to change.");
        Assert.AreEqual(1, host.Root.Journal.CurrentIndex, "Expected the entry of the dialog to stay the current one.");
    }

    [TestMethod]
    [DataRow(null, DisplayName = "going back")]
    [DataRow("Building/b1/Assets", DisplayName = "going to a route of another page")]
    public async Task A_navigation_from_another_thread_must_close_the_dialog_on_the_thread_of_the_user_interface(string? route)
    {
        var (host, _) = await OpenMenuWithDialog(true);
        using var _ = host;
        var dialog = Dialog(host);
        host.Services.GetRequiredService<ImmediateDispatcher>().HasThreadAccess = false;

        var response = route is null
            ? await host.Root.GoBackAsync(this)
            : await host.Root.NavigateToAsync(this, host.Root.ParseRoute(route));

        Assert.IsTrue(response.Success, "Expected the page to be shown.");
        Assert.IsFalse(dialog.IsOpen, "Expected the dialog to be closed.");
    }

    [TestMethod]
    [DataRow(true, "/Login", "Login", DisplayName = "a text route from the root")]
    [DataRow(false, "Assets", "Building/b1/Assets", DisplayName = "a text route of the region of the page")]
    public async Task A_route_to_another_page_must_close_the_dialog_over_the_page(bool fromRoot, string route, string shown)
    {
        var (host, layout) = await OpenMenuWithDialog(true);
        using var _ = host;
        var dialog = Dialog(host);

        var response = await (fromRoot ? host.Root : layout).NavigateRouteAsync(this, route);

        Assert.IsTrue(response.Success, "Expected the page to open.");
        Assert.IsFalse(dialog.IsOpen, "Expected the dialog not to stay over another page.");
        Assert.AreEqual(shown, host.Root.ActualRoute.ToPath(), "Expected the page without the dialog.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Menu", "Building/b1/Menu/!AddAsset", shown }, Paths(host), "Expected the new page after the dialog.");
    }

    [TestMethod]
    public async Task A_route_that_fails_after_it_closed_a_dialog_must_not_leave_the_history_at_the_dialog()
    {
        var server = new BuildingServer();
        using var host = TestRoutes.CreateHost(server);
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu/!AddAsset");
        var dialog = Dialog(host);
        server.IsDown = true;

        var response = await host.Root.NavigateRouteAsync(this, "/Building/b2/Menu");

        Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the menu not to open without its building.");
        Assert.IsFalse(dialog.IsOpen, "Expected the dialog to be closed, as its page is replaced.");
        Assert.AreEqual("Building/b2", host.Root.Journal.Current!.Path, "Expected the entry of the page that is shown.");
    }

    [TestMethod]
    [DataRow(true, DisplayName = "over the page that was shown")]
    [DataRow(false, DisplayName = "together with its page")]
    public async Task A_route_that_fails_after_it_closed_a_dialog_that_was_opened_meanwhile_must_not_record_the_dialog(bool isPageShown)
    {
        var rules = new TaskCompletionSource<bool>();
        using var host = NavigationTestHost.Create(
            RegisterPageWithDialogs,
            services => services.RemoveAll<IAuthorizationService>().AddSingleton<IAuthorizationService>(
                new GatedAuthorizationService(route => route.ToPath() == "Other" ? rules.Task : null)));
        host.Plan.Intercept = (_, request) => request.NameSegment.Name == "Other" ? new NavigationResult("The page cannot be created") : null;
        if (isPageShown) await host.Root.NavigateRouteAsync(this, "Login");
        var changes = new List<RouteChangedEventArgs>();
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (_, e) => changes.Add(e);
        var leaving = host.Root.NavigateRouteAsync(this, "Other").AsTask();
        var opened = await host.Root.NavigateRouteAsync(this, isPageShown ? "!Confirm" : "Login/!Confirm");
        var dialog = Dialog(host);

        rules.SetResult(true);
        var response = await leaving;

        Assert.IsTrue(opened.Success, "Expected the dialog to open while the route waits for the rules.");
        Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the page not to be created.");
        Assert.IsFalse(dialog.IsOpen, "Expected the dialog to be closed, as its page was to be replaced.");
        Assert.AreSequenceEqual(new[] { "Login" }, Paths(host), "Expected the page that is shown in the history, without the dialog that is closed.");
        var change = Assert.ContainsSingle(changes, "Expected one announcement for both.");
        Assert.AreEqual("Login", change.Response!.Route.ToPath(), "Expected the page to be announced and not the dialog that is closed.");
        Assert.AreSame(host.Root.LeafNavigator, change.Navigator, "Expected the region that is the innermost one now.");
    }

    [TestMethod]
    public async Task A_page_that_fails_after_a_newer_page_was_shown_must_leave_the_dialog_over_that_page()
    {
        using var host = NavigationTestHost.Create(RegisterPageWithDialogs);
        var creation = new TaskCompletionSource();
        host.Plan.Hold = (_, request) => request.NameSegment.Name == "Other" ? creation.Task : null;
        var failing = host.Root.NavigateRouteAsync(this, "Other").AsTask();
        await host.Root.NavigateRouteAsync(this, "Login/!Confirm");
        var dialog = Dialog(host);

        creation.SetException(new InvalidOperationException("The page cannot be created"));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => failing);

        Assert.IsTrue(dialog.IsOpen, "Expected the dialog of the newer page to stay on the screen.");
        Assert.AreEqual("Login/!Confirm", host.Root.ActualRoute.ToPath(), "Expected the newer page with its dialog.");
    }

    [TestMethod]
    public async Task A_page_that_fails_while_a_newer_page_is_created_must_leave_the_dialog_of_that_page()
    {
        var (host, opening) = await CreateHostWhereReportOpensEdit("Other");
        using var _ = host;
        var creation = new TaskCompletionSource();
        var creationOfNewer = new TaskCompletionSource();
        var opensDialog = host.Plan.Hold!;
        host.Plan.Hold = (navigator, request) =>
        {
            opensDialog(navigator, request);
            return request.NameSegment.Name == "Report" ? creationOfNewer.Task : creation.Task;
        };
        var failing = host.Root.NavigateRouteAsync(this, "Login").AsTask();
        var showing = host.Root.NavigateRouteAsync(this, "Report/2").AsTask();
        await opening();

        creation.SetException(new InvalidOperationException("The page cannot be created"));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => failing);
        var routeWhileCreating = host.Root.ActualRoute.ToPath();
        creationOfNewer.SetResult();
        var shown = await showing;

        Assert.AreEqual("Report/2/!Edit", routeWhileCreating, "Expected the dialog over the page that has opened it.");
        Assert.IsTrue(shown.Success, "Expected the newer page to be shown.");
        Assert.AreEqual("Report/2/!Edit", host.Root.ActualRoute.ToPath(), "Expected the newer page with its dialog.");
    }

    [TestMethod]
    public async Task A_route_must_not_replace_the_page_below_a_dialog_that_refuses_to_close()
    {
        var (host, layout) = await OpenMenuWithDialog(true);
        using var _ = host;
        var dialog = Dialog(host);
        dialog.RefusesToClose = true;
        var paths = Paths(host);

        var response = await host.Root.NavigateRouteAsync(this, "/Login");

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the navigation not to happen.");
        Assert.AreEqual("The dialog 'AddAsset' did not close", Assert.ContainsSingle(failed.Errors!), "Expected the reason.");
        Assert.AreSame(dialog, host.Root.LeafNavigator, "Expected the dialog to stay over its page.");
        Assert.AreSame(layout, host.Root.ChildNavigator, "Expected the pages below the root to stay.");
        Assert.AreSequenceEqual(paths, Paths(host), "Expected the history not to change.");
    }

    [TestMethod]
    [DataRow(true, DisplayName = "going to a whole route")]
    [DataRow(false, DisplayName = "navigating the region of the page")]
    public async Task A_superseded_navigation_that_waits_for_the_user_interface_thread_must_not_close_the_dialog(bool isWholeRoute)
    {
        using var host = NavigationTestHost.Create(RegisterPageWithDialogs);
        // Only the dialog Edit has a region, as a page with dialogs only has none
        host.Plan.ChildNavigatorType = segment => segment.Name == "Edit" ? typeof(FakeNavigator) : null;
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, "Login/!Edit");
        var dialog = Dialog(host);
        await dialog.ChildNavigator!.NavigateRouteAsync(this, "Name");
        var dispatcher = host.Services.GetRequiredService<ImmediateDispatcher>();
        var queue = new TaskCompletionSource();
        void HoldClosing(object? sender, Routing.Route route)
        {
            host.Status.NavigationStarted -= HoldClosing;
            // The next call that waits for the thread of the user interface closes the dialog
            dispatcher.HoldNextAction = queue.Task;
        }

        host.Status.NavigationStarted += HoldClosing;
        dispatcher.HasThreadAccess = false;
        var leaving = (isWholeRoute
            ? host.Root.NavigateToAsync(this, host.Root.ParseRoute("Other"))
            : host.Root.NavigateRouteAsync(this, "Other")).AsTask();
        dispatcher.HasThreadAccess = true;

        var back = await host.Root.GoBackAsync(this);
        queue.SetResult();
        var response = await leaving;

        Assert.IsTrue(back.Success, "Expected the later move to stay in the dialog.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the earlier navigation to be given up.");
        Assert.IsTrue(dialog.IsOpen, "Expected the dialog that the later move keeps to stay open.");
        Assert.AreEqual("Login/!Edit", host.Root.ActualRoute.ToPath(), "Expected the page of the later move.");
        Assert.AreEqual("Login/!Edit", host.Root.Journal.Current!.Path, "Expected the entry of the page that is shown.");
    }

    [TestMethod]
    public async Task Going_back_over_a_dialog_must_announce_the_change_once_with_the_position_already_moved()
    {
        var (host, layout) = await OpenMenuWithDialog(true);
        using var _ = host;
        var seen = new List<string?>();
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (s, e) => seen.Add(host.Root.Journal.Current?.Path);

        await layout.GoBackAsync(this);

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu" }, seen, "Expected one announcement, although only the dialog closed, and the entry of the page to be current by then.");
    }

    [TestMethod]
    public async Task NavigateToAsync_must_announce_a_route_that_only_closes_a_dialog()
    {
        var (host, _) = await OpenMenuWithDialog(true);
        using var _ = host;
        var announced = new List<string>();
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (s, e) => announced.Add(host.Root.ActualRoute.ToPath());

        var response = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Building/b1/Menu"));

        Assert.IsTrue(response.Success, "Expected the dialog to close.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Menu" }, announced, "Expected one announcement, which finds the page and not the dialog.");
    }

    [TestMethod]
    public async Task Going_forward_must_open_the_dialog_again()
    {
        var (host, layout) = await OpenMenuWithDialog(true);
        using var _ = host;
        await layout.GoBackAsync(this);

        var response = await layout.GoForwardAsync(this);

        Assert.IsTrue(response.Success, "Expected the dialog to open again.");
        Assert.IsTrue(Dialog(host).IsOpen, "Expected a dialog over the page.");
        Assert.AreEqual(1, host.Root.Journal.CurrentIndex, "Expected the position of the dialog entry.");
    }

    [TestMethod]
    public async Task Going_forward_must_open_a_dialog_without_a_data_segment_with_the_data_that_it_was_opened_with()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var layout = (FakeNavigator)host.Root.ChildNavigator!;
        await layout.NavigateRouteAsync(this, "!AddAsset", NavigationData.Empty.SetItem("Note", "Boiler"));
        await host.Root.GoBackAsync(this);

        var response = await host.Root.GoForwardAsync(this);

        Assert.IsTrue(response.Success, "Expected the dialog to open again.");
        Assert.IsTrue(host.Root.ActualRoute.Data.TryGetValue("Note", out var note), "Expected the route of the dialog to have the data that the dialog was opened with.");
        Assert.AreEqual("Boiler", note, "Expected the value that the dialog was opened with.");
    }

    [TestMethod]
    public async Task Closing_the_dialog_with_its_own_buttons_must_move_the_history_back()
    {
        var (host, _) = await OpenMenuWithDialog(true);
        using var _ = host;

        Dialog(host).CloseByUser();

        Assert.AreEqual("Building/b1/Menu", host.Root.Journal.Current!.Path, "Expected the page below the dialog to be the current entry.");
        Assert.IsTrue(host.Root.Journal.CanGoForward, "Expected the dialog to be available through Forward.");
    }

    [TestMethod]
    [DataRow(HistoryMode.Push, "Login,Building/b1/Menu,Building/b1/Menu/!AddAsset", DisplayName = "added")]
    [DataRow(HistoryMode.Replace, "Building/b1/Menu,Building/b1/Menu/!AddAsset", DisplayName = "in place of the current entry")]
    [DataRow(HistoryMode.Reset, "Building/b1/Menu,Building/b1/Menu/!AddAsset", DisplayName = "in a cleared history")]
    public async Task A_dialog_that_is_opened_with_its_page_must_have_the_entry_of_the_page_before_its_own(HistoryMode mode, string expected)
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Login");

        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu/!AddAsset", historyMode: mode);

        Assert.AreSequenceEqual(expected.Split(','), Paths(host), "Expected the same entries as when the dialog is opened over its page.");
        Assert.IsFalse(host.Root.Journal.CanGoForward, "Expected the dialog to be the current entry.");
    }

    [TestMethod]
    public async Task Closing_a_dialog_that_was_opened_with_its_page_must_move_the_history_back_to_the_page()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Login");
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu/!AddAsset");

        Dialog(host).CloseByUser();

        Assert.AreEqual("Building/b1/Menu", host.Root.Journal.Current!.Path, "Expected the page that is left to be the current entry.");
        Assert.IsTrue(host.Root.Journal.CanGoForward, "Expected the dialog to be available through Forward, as when it was opened over the page.");
    }

    [TestMethod]
    public async Task Going_back_from_a_dialog_that_was_opened_with_its_page_must_only_close_the_dialog()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Login");
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu/!AddAsset");
        var dialog = Dialog(host);

        var response = await host.Root.GoBackAsync(this);

        Assert.IsTrue(response.Success, "Expected going back to succeed.");
        Assert.IsFalse(dialog.IsOpen, "Expected the dialog to be closed.");
        Assert.AreEqual("Building/b1/Menu", host.Root.ActualRoute.ToPath(), "Expected the page of the dialog, not the page before both.");
    }

    [TestMethod]
    public async Task A_dialog_that_takes_the_place_of_another_must_not_repeat_the_entry_of_the_page()
    {
        using var host = NavigationTestHost.Create(RegisterPageWithDialogs);
        await host.Root.NavigateRouteAsync(this, "Login/!Confirm");

        await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Login/!Edit"), HistoryMode.Replace);

        Assert.AreSequenceEqual(new[] { "Login", "Login/!Edit" }, Paths(host), "Expected the page once, before the dialog that is open.");
    }

    [TestMethod]
    public async Task Closing_a_dialog_after_its_page_changed_must_move_the_history_back_to_the_page_below_it()
    {
        using var host = NavigationTestHost.Create(RegisterPageWithDialogs);
        await host.Root.NavigateRouteAsync(this, "Login/!Edit");
        host.Root.Journal.RecordShown(host.Root.ParseRoute("Login/!Edit/Name"), HistoryMode.Push);
        var pathsWithTheDialog = Paths(host);

        Dialog(host).CloseByUser();

        Assert.AreSequenceEqual(new[] { "Login", "Login/!Edit", "Login/!Edit/Name" }, pathsWithTheDialog, "Expected no entry of the page between the pages of one dialog, which hides it all the time.");
        Assert.AreSequenceEqual(pathsWithTheDialog, Paths(host), "Expected the pages of the dialog to stay available through Forward.");
        Assert.AreEqual(0, host.Root.Journal.CurrentIndex, "Expected the page that is shown to be current.");
    }

    [TestMethod]
    public async Task Closing_a_dialog_with_pages_whose_page_the_history_dropped_must_leave_nothing_of_the_dialog_before_the_page()
    {
        using var host = NavigationTestHost.Create(RegisterPageWithDialogs, configureOptions: options => options with { JournalCapacity = 2 });
        await host.Root.NavigateRouteAsync(this, "Login/!Edit");
        await host.Root.LeafNavigator.NavigateRouteAsync(this, "Name");
        var pathsWithTheDialog = Paths(host);

        Dialog(host).CloseByUser();

        Assert.AreSequenceEqual(new[] { "Login/!Edit", "Login/!Edit/Name" }, pathsWithTheDialog, "Expected the history to have dropped the page under the dialog.");
        Assert.AreEqual("Login", host.Root.Journal.Current!.Path, "Expected the page that is shown to be current.");
        Assert.IsFalse(host.Root.Journal.CanGoBack, "Expected Back not to open the dialog that is closed.");
        Assert.AreSequenceEqual(new[] { "Login", "Login/!Edit/Name" }, Paths(host), "Expected the page in the place of the first entry of the dialog, and the last one available through Forward.");
    }

    [TestMethod]
    [DataRow(false, HistoryMode.Push, DisplayName = "requested over the page")]
    [DataRow(true, HistoryMode.Push, DisplayName = "requested inside the dialog")]
    [DataRow(false, HistoryMode.Replace, DisplayName = "in place of the entry of the dialog")]
    public async Task A_dialog_must_take_the_place_of_the_dialog_that_is_open(bool isInsideDialog, HistoryMode historyMode)
    {
        using var host = NavigationTestHost.Create(RegisterPageWithDialogs);
        await host.Root.NavigateRouteAsync(this, "Login/!Confirm");
        var confirm = Dialog(host);

        var response = await (isInsideDialog ? host.Root.LeafNavigator : host.Root).NavigateRouteAsync(this, "!Edit", historyMode: historyMode);

        Assert.IsTrue(response.Success, "Expected the dialog to be opened.");
        Assert.IsFalse(confirm.IsOpen, "Expected the dialog that was open to be closed, because only one is open at a time.");
        Assert.IsTrue(Dialog(host).IsOpen, "Expected the new dialog to be open.");
        Assert.AreEqual("Login/!Edit", host.Root.ActualRoute.ToPath(), "Expected the new dialog over the page.");
        Assert.AreSequenceEqual(new[] { "Login", "Login/!Edit" }, Paths(host), "Expected the new dialog in the place of the one that is closed.");
        Dialog(host).CloseByUser();
        Assert.AreEqual("Login", host.Root.Journal.Current!.Path, "Expected the closing of the new dialog to lead to the page.");
    }

    [TestMethod]
    public async Task A_dialog_must_not_take_the_place_of_a_dialog_that_refuses_to_close()
    {
        using var host = NavigationTestHost.Create(RegisterPageWithDialogs);
        await host.Root.NavigateRouteAsync(this, "Login/!Confirm");
        var confirm = Dialog(host);
        confirm.RefusesToClose = true;

        var response = await host.Root.NavigateRouteAsync(this, "!Edit");

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected no second dialog.");
        Assert.AreSequenceEqual(new[] { "The dialog 'Confirm' did not close" }, failed.Errors, "Expected the reason.");
        Assert.IsTrue(confirm.IsOpen, "Expected the dialog to stay.");
        Assert.AreEqual("Login/!Confirm", host.Root.ActualRoute.ToPath(), "Expected the route of the dialog that stays.");
        Assert.AreEqual("Login/!Confirm", host.Root.Journal.Current!.Path, "Expected the history to stay at that dialog.");
    }

    [TestMethod]
    public async Task A_dialog_that_the_rules_refuse_must_leave_the_dialog_that_is_open()
    {
        using var host = NavigationTestHost.Create(
            RegisterPageWithDialogs,
            services => services.RemoveAll<IAuthorizationService>().AddSingleton<IAuthorizationService>(
                new PredicateAuthorizationService(route => !route.ToPath().EndsWith("!Edit", StringComparison.Ordinal))));
        await host.Root.NavigateRouteAsync(this, "Login/!Confirm");
        var confirm = Dialog(host);

        var response = await host.Root.NavigateRouteAsync(this, "!Edit");

        Assert.IsInstanceOfType<NavigationDeniedResponse>(response, "Expected the dialog to be refused.");
        Assert.IsTrue(confirm.IsOpen, "Expected nothing to close for a dialog that is not allowed.");
        Assert.AreEqual("Login/!Confirm", host.Root.Journal.Current!.Path, "Expected the history to stay at that dialog.");
    }

    [TestMethod]
    [DataRow("Confirm", DisplayName = "another dialog")]
    [DataRow("Edit", DisplayName = "the same dialog")]
    public async Task A_dialog_that_was_opened_while_a_route_with_a_dialog_waited_for_the_rules_must_stay(string opened)
    {
        var rules = new TaskCompletionSource<bool>();
        var isHeld = false;
        using var host = NavigationTestHost.Create(
            RegisterPageWithDialogs,
            services => services.RemoveAll<IAuthorizationService>().AddSingleton<IAuthorizationService>(
                new GatedAuthorizationService(route => isHeld && route.ToPath() == "Login/!Edit" ? rules.Task : null)));
        await host.Root.NavigateRouteAsync(this, "Login");
        isHeld = true;
        var waiting = host.Root.NavigateToAsync(this, host.Root.ParseRoute("Login/!Edit")).AsTask();
        isHeld = false;
        await host.Root.NavigateRouteAsync(this, "!" + opened);
        var dialog = Dialog(host);

        rules.SetResult(true);
        var response = await waiting;

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the older navigation to be given up.");
        Assert.IsTrue(dialog.IsOpen, "Expected the dialog that was opened last to stay.");
        Assert.AreSame(dialog, Dialog(host), "Expected no other dialog in its place.");
        Assert.AreEqual("Login/!" + opened, host.Root.ActualRoute.ToPath(), "Expected the route of the dialog that is open.");
        Assert.AreSequenceEqual(new[] { "Login", "Login/!" + opened }, Paths(host), "Expected the dialog once in the history.");
    }

    [TestMethod]
    public async Task Closing_a_dialog_whose_page_the_history_dropped_must_show_the_page_in_the_entry_of_the_dialog()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer(), configureOptions: options => options with { JournalCapacity = 1 });
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu/!AddAsset");

        Dialog(host).CloseByUser();

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu" }, Paths(host), "Expected the only entry not to keep the dialog that is closed.");
        Assert.AreEqual(0, host.Root.Journal.CurrentIndex, "Expected the position to stay.");
    }

    [TestMethod]
    public async Task Closing_a_dialog_while_its_opening_waits_to_be_recorded_must_move_the_history_back()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        var queue = new TaskCompletionSource();
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        host.Services.GetRequiredService<ImmediateDispatcher>().HoldNextAction = queue.Task;
        var opening = host.Root.ChildNavigator!.NavigateRouteAsync(this, "!AddAsset").AsTask();

        Dialog(host).CloseByUser();
        queue.SetResult();
        await opening;

        Assert.AreEqual("Building/b1/Menu", host.Root.Journal.Current!.Path, "Expected the closed dialog not to become the current entry afterwards.");
        Assert.IsTrue(host.Root.Journal.CanGoForward, "Expected the dialog to be available through Forward.");
    }

    [TestMethod]
    public async Task A_page_inside_a_dialog_must_be_shown_in_the_region_of_the_dialog()
    {
        using var host = NavigationTestHost.Create(RegisterPageWithDialogs);

        var response = await host.Root.NavigateRouteAsync(this, "Login/!Edit/Name");

        Assert.IsTrue(response.Success, "Expected the region inside the dialog to show the page.");
        Assert.AreSame(Dialog(host), host.Root.LeafNavigator.Parent, "Expected the page in the region right inside the dialog.");
        Assert.AreSequenceEqual(new[] { "Login", "Login/!Edit/Name" }, Paths(host), "Expected the dialog with its page after the page below it.");
    }

    [TestMethod]
    public async Task A_page_inside_a_dialog_must_not_replace_the_page_below_the_dialog()
    {
        using var host = NavigationTestHost.Create((views, _, routes) =>
        {
            views.Register(new ViewMap<PageView>());
            routes.Register((v, _) => [
                new NameSegment(
                    "Layout",
                    v[typeof(PageView)],
                    nested: [
                        new NameSegment("Home", v[typeof(PageView)], nested: [new NameSegment("Tab", v[typeof(PageView)])]),
                        new DialogSegment("Edit", v[typeof(PageView)], nested: [new NameSegment("Name", v[typeof(PageView)])])
                    ])
            ]);
        });
        await host.Root.NavigateRouteAsync(this, "Layout/Home");
        var layout = host.Root.ChildNavigator!;
        var home = (FakeNavigator)layout.ChildNavigator!;

        // The dialog is requested through the region of the layout and shown over the region inside the home page
        var response = await layout.NavigateRouteAsync(this, "!Edit/Name");

        Assert.IsTrue(response.Success, "Expected the region inside the dialog to show the page.");
        Assert.IsEmpty(home.Requests, "Expected the region below the dialog to stay as it is.");
        Assert.AreEqual("Layout/Home/!Edit/Name", host.Root.ActualRoute.ToPath(), "Expected the page inside the dialog over the home page.");
    }

    /// <summary>
    /// Opens the dialog Edit with its page Name over the page Home, whose region shows no page.
    /// </summary>
    private static async Task<NavigationTestHost> OpenDialogOverEmptyRegion()
    {
        var host = NavigationTestHost.Create((views, _, routes) =>
        {
            views.Register(new ViewMap<PageView>());
            routes.Register((v, _) => [
                new NameSegment(
                    "Home",
                    v[typeof(PageView)],
                    nested: [
                        new NameSegment("Tab", v[typeof(PageView)]),
                        new DialogSegment(
                            "Edit",
                            v[typeof(PageView)],
                            nested: [new NameSegment("Name", v[typeof(PageView)]), new NameSegment("Color", v[typeof(PageView)])])
                    ])
            ]);
        });
        var response = await host.Root.NavigateRouteAsync(typeof(NavigationDialogTests), "Home/!Edit/Name");
        Assert.IsTrue(response.Success, "Expected the dialog to open.");
        return host;
    }

    [TestMethod]
    public async Task A_move_to_the_route_that_is_shown_must_keep_its_dialog_over_a_region_that_shows_no_page()
    {
        using var host = await OpenDialogOverEmptyRegion();
        var dialog = Dialog(host);

        var response = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Home/!Edit/Name"));

        Assert.IsTrue(response.Success, "Expected the route that is shown already to be a success.");
        Assert.AreEqual(0, dialog.CloseCount, "Expected the dialog, which is right, not to be closed.");
        Assert.AreSame(dialog, Dialog(host), "Expected the dialog that was open and not another one.");
    }

    [TestMethod]
    public async Task Going_back_between_the_pages_of_a_dialog_must_keep_the_dialog_over_a_region_that_shows_no_page()
    {
        using var host = await OpenDialogOverEmptyRegion();
        var dialog = Dialog(host);
        await dialog.ChildNavigator!.NavigateRouteAsync(this, "Color");

        var response = await host.Root.GoBackAsync(this);

        Assert.IsTrue(response.Success, "Expected going back to succeed.");
        Assert.AreEqual("Home/!Edit/Name", host.Root.ActualRoute.ToPath(), "Expected the page of the entry in the dialog.");
        Assert.AreEqual("Home/!Edit/Name", host.Root.Journal.Current!.Path, "Expected the history to stand at the entry.");
        Assert.AreEqual(0, dialog.CloseCount, "Expected the dialog, which is right, not to be closed.");
    }

    [TestMethod]
    [DataRow(0, DisplayName = "requested through the root")]
    [DataRow(1, DisplayName = "requested through the region of the layout")]
    [DataRow(2, DisplayName = "requested through the region of the page")]
    public async Task Retry_of_a_dialog_that_is_declared_above_its_page_must_show_the_page_below_it_again(int depth)
    {
        using var host = NavigationTestHost.Create((views, _, routes) =>
        {
            views.Register(new ViewMap<PageView>());
            routes.Register((v, _) => [
                new NameSegment(
                    "Layout",
                    v[typeof(PageView)],
                    nested: [
                        new NameSegment("Home", v[typeof(PageView)], nested: [new NameSegment("Tab", v[typeof(PageView)])]),
                        new NameSegment("Other", v[typeof(PageView)]),
                        new DialogSegment("Edit", v[typeof(PageView)], nested: [new NameSegment("Name", v[typeof(PageView)])])
                    ])
            ]);
        });
        await host.Root.NavigateRouteAsync(this, "Layout/Home/Tab");
        Navigator requester = host.Root;
        for (var i = 0; i < depth; i++) requester = requester.RequireChildNavigator();
        host.Plan.Intercept = (_, request) => request.NameSegment.Name == "Name" ? new NavigationResult("The page cannot be shown") : null;
        var opened = await requester.NavigateRouteAsync(this, "!Edit/Name");
        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(opened, "Expected the page inside the dialog to fail.");
        Assert.AreEqual("Layout/Home/Tab/!Edit/Name", failed.Route.ToPath(), "Expected the route from the root to the page that failed.");
        host.Plan.Intercept = null;
        await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Layout/Other"));

        var response = await failed.Retry!();

        Assert.AreEqual("Layout/Home/Tab/!Edit/Name", failed.RequestedRoute!.ToPath(), "Expected the requested route to start with the page below the dialog.");
        Assert.IsTrue(response.Success, "Expected the retry to open the page and the dialog.");
        Assert.AreEqual("Layout/Home/Tab/!Edit/Name", host.Root.ActualRoute.ToPath(), "Expected the dialog over the page that it was requested over.");
    }

    [TestMethod]
    [DataRow(false, DisplayName = "and is shown")]
    [DataRow(true, DisplayName = "and fails")]
    public async Task Closing_a_dialog_while_the_page_inside_it_loads_must_leave_the_page_below_it(bool fails)
    {
        using var host = NavigationTestHost.Create(RegisterPageWithDialogs);
        var creation = new TaskCompletionSource();
        host.Plan.Hold = (_, request) => request.NameSegment.Name == "Name" ? creation.Task : null;
        var opening = host.Root.NavigateRouteAsync(this, "Login/!Edit/Name").AsTask();

        Dialog(host).CloseByUser();
        if (fails) creation.SetException(new InvalidOperationException("The view is gone."));
        else creation.SetResult();
        var response = await opening;

        Assert.IsTrue(response.Success, "Expected no failure, because the user closed the dialog.");
        Assert.AreSequenceEqual(new[] { "Login" }, Paths(host), "Expected the page that is shown, and no entry of the closed dialog.");
    }

    [TestMethod]
    [DataRow("Layout/Home/!Edit/Name", "/Login", "Login", DisplayName = "a page around the one under the dialog is replaced")]
    [DataRow("Layout/Home/!Edit/Name", "/Layout/Other", "Layout/Other", DisplayName = "the page under the dialog is replaced")]
    [DataRow("!Edit/Name", "/Layout/Other", "Layout/Other", DisplayName = "the page under a dialog that was requested through the root is replaced")]
    public async Task A_page_inside_a_dialog_must_be_given_up_when_a_newer_navigation_closes_the_dialog_and_replaces_the_page_under_it(
        string route,
        string newer,
        string shown
    )
    {
        using var host = NavigationTestHost.Create((views, _, routes) =>
        {
            views.Register(new ViewMap<PageView>());
            routes.Register((v, _) => [
                new NameSegment("Login", v[typeof(PageView)]),
                new NameSegment(
                    "Layout",
                    v[typeof(PageView)],
                    nested: [
                        new NameSegment("Home", v[typeof(PageView)]),
                        new NameSegment("Other", v[typeof(PageView)]),
                        new DialogSegment("Edit", v[typeof(PageView)], nested: [new NameSegment("Name", v[typeof(PageView)])])
                    ])
            ]);
        });
        await host.Root.NavigateRouteAsync(this, "Layout/Home");
        var creation = new TaskCompletionSource();
        host.Plan.Hold = (_, request) => request.NameSegment.Name == "Name" ? creation.Task : null;
        var opening = host.Root.NavigateRouteAsync(this, route).AsTask();
        var dialog = Dialog(host);
        var replaced = await host.Root.NavigateToAsync(this, host.Root.ParseRoute(newer));

        creation.SetResult();
        var response = await opening;

        Assert.IsTrue(replaced.Success, "Expected the newer page to be shown.");
        Assert.IsFalse(dialog.IsOpen, "Expected the dialog to be closed for it.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation to be given up, as the user has not closed its dialog.");
        Assert.AreEqual(shown, host.Root.ActualRoute.ToPath(), "Expected the newer page to stay.");
        Assert.AreEqual(shown, host.Root.Journal.Current!.Path, "Expected the history to have it.");
    }

    [TestMethod]
    public async Task Closing_a_dialog_as_soon_as_it_is_shown_must_not_be_a_failure()
    {
        using var host = NavigationTestHost.Create(RegisterPageWithDialogs);
        var regionOf = host.Plan.ChildNavigatorType;
        host.Plan.ChildNavigatorType = segment =>
        {
            // The dialog has loaded, and the navigation has not gone on yet
            if (segment.Name == "Edit") Dialog(host).CloseByUser();
            return regionOf(segment);
        };

        var response = await host.Root.NavigateRouteAsync(this, "Login/!Edit/Name");

        Assert.IsTrue(response.Success, "Expected no failure, because the user closed the dialog.");
        Assert.AreEqual("Login", host.Root.ActualRoute.ToPath(), "Expected the page below the dialog.");
        Assert.AreSequenceEqual(new[] { "Login" }, Paths(host), "Expected the page that is shown, and no entry of the closed dialog.");
    }

    [TestMethod]
    public async Task A_dialog_must_be_given_up_when_a_newer_navigation_replaces_its_page_before_the_dialog_has_loaded()
    {
        using var host = NavigationTestHost.Create(RegisterPageWithDialogs);
        await host.Root.NavigateRouteAsync(this, "Login");
        var regionOf = host.Plan.ChildNavigatorType;
        Task<NavigationResponse>? newer = null;
        host.Plan.ChildNavigatorType = segment =>
        {
            // The dialog is on the screen, and its navigation still waits for its view
            if (segment.Name == "Edit") newer = host.Root.NavigateRouteAsync(this, "Other").AsTask();
            return regionOf(segment);
        };

        var response = await host.Root.NavigateRouteAsync(this, "!Edit/Name");
        var replaced = await newer!;

        Assert.IsTrue(replaced.Success, "Expected the newer page to be shown.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the dialog to be given up, as the user has not closed it.");
        Assert.AreEqual("Other", host.Root.ActualRoute.ToPath(), "Expected the newer page to stay.");
        Assert.AreSequenceEqual(new[] { "Login", "Other" }, Paths(host), "Expected no entry of the dialog.");
    }

    [TestMethod]
    public async Task Closing_a_dialog_that_forward_opens_while_the_page_inside_it_loads_must_move_the_history_back()
    {
        using var host = NavigationTestHost.Create(RegisterPageWithDialogs);
        await host.Root.NavigateRouteAsync(this, "Login/!Edit/Name");
        await host.Root.GoBackAsync(this);
        var creation = new TaskCompletionSource();
        host.Plan.Hold = (_, request) => request.NameSegment.Name == "Name" ? creation.Task : null;
        var forward = host.Root.GoForwardAsync(this).AsTask();

        Dialog(host).CloseByUser();
        creation.SetResult();
        await forward;

        Assert.AreEqual("Login", host.Root.Journal.Current!.Path, "Expected the page that is shown to be current, and not the closed dialog.");
        Assert.IsTrue(host.Root.Journal.CanGoForward, "Expected the dialog to be available through Forward.");
    }

    [TestMethod]
    public async Task Closing_the_dialog_after_the_history_moved_on_must_not_move_it_back()
    {
        var (host, _) = await OpenMenuWithDialog(true);
        using var _ = host;
        var dialog = Dialog(host);
        host.Root.Journal.Record(host.Root.ParseRoute("Login"), HistoryMode.Push);

        dialog.CloseByUser();

        Assert.AreEqual("Login", host.Root.Journal.Current!.Path, "Expected a dialog that is not the current entry to leave the position alone.");
    }

    [TestMethod]
    public async Task A_dialog_must_not_be_an_entry_when_the_option_is_off()
    {
        var (host, _) = await OpenMenuWithDialog(false);
        using var _ = host;

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu" }, Paths(host), "Expected the history to hold the page below the dialog.");
        Assert.IsTrue(Dialog(host).IsOpen, "Expected the dialog to be open all the same.");
    }

    [TestMethod]
    public async Task Going_back_with_a_dialog_that_is_not_an_entry_must_close_it_and_show_the_previous_page()
    {
        var (host, layout) = await OpenMenuWithDialog(false);
        using var _ = host;
        await layout.NavigateRouteAsync(this, "/Login");
        await host.Root.NavigateRouteAsync(this, "Building/b1/Assets");
        var layout2 = (FakeNavigator)host.Root.ChildNavigator!;
        await layout2.NavigateRouteAsync(this, "!AddAsset");
        var dialog = Dialog(host);

        var response = await layout2.GoBackAsync(this);

        Assert.IsTrue(response.Success, "Expected going back to succeed.");
        Assert.AreEqual(1, dialog.CloseCount, "Expected the dialog to be closed, as its page is replaced.");
        Assert.AreEqual("Login", host.Root.Journal.Current!.Path, "Expected the page before the page below the dialog.");
    }

    [TestMethod]
    public async Task Closing_a_dialog_that_is_not_an_entry_must_leave_the_history_alone()
    {
        var (host, _) = await OpenMenuWithDialog(false);
        using var _ = host;

        Dialog(host).CloseByUser();

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu" }, Paths(host), "Expected the history not to change.");
        Assert.AreEqual(0, host.Root.Journal.CurrentIndex, "Expected the position not to move.");
    }

    [TestMethod]
    public async Task A_route_text_with_a_dialog_must_open_the_dialog_over_the_page()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());

        var response = await host.Root.NavigateRouteAsync(this, "Building/b1/Menu/!AddAsset");

        Assert.IsTrue(response.Success, "Expected the page and the dialog to open.");
        Assert.IsTrue(Dialog(host).IsOpen, "Expected the dialog over the page.");
        Assert.AreEqual("Building/b1/Menu/!AddAsset", host.Root.Journal.Current!.Path, "Expected the dialog to be in the location.");
    }

    /// <summary>
    /// Creates a host whose page Login asks for the dialog Welcome while it is created, and whose rules hold the dialog
    /// back until the test completes them. The page Other is a page that can replace Login.
    /// </summary>
    /// <param name="rules">What the rules of the dialog wait for.</param>
    /// <param name="heldAsk">
    /// The number of the ask that is held back: the first one comes before the dialog is created, the second one right
    /// before it is opened.
    /// </param>
    /// <returns>The host and the request of the dialog, which exists once Login is created.</returns>
    private static (NavigationTestHost Host, Func<Task<NavigationResponse>> Asking) CreateHostWhereLoginAsksForWelcome(TaskCompletionSource<bool> rules, int heldAsk = 1)
    {
        var asks = 0;
        var host = NavigationTestHost.Create(
            (views, _, routes) =>
            {
                views.Register(new ViewMap<PageView>());
                routes.Register((v, _) => [
                    new NameSegment("Login", v[typeof(PageView)]),
                    new NameSegment("Other", v[typeof(PageView)]),
                    new DialogSegment("Welcome", v[typeof(PageView)])
                ]);
            },
            services => services.RemoveAll<IAuthorizationService>().AddSingleton<IAuthorizationService>(
                new GatedAuthorizationService(asked => asked.ToPath() == "!Welcome" && ++asks == heldAsk ? rules.Task : null)
            )
        );
        Task<NavigationResponse>? asking = null;
        // The view model of a page is created before the region records the page
        host.Plan.Hold = (navigator, request) =>
        {
            if (request.NameSegment.Name == "Login") asking = navigator.NavigateDialogSegmentAsync(typeof(NavigationDialogTests), "Welcome").AsTask();
            return null;
        };
        return (host, () => asking!);
    }

    [TestMethod]
    public async Task A_dialog_that_a_page_asks_for_while_it_is_created_must_be_opened_over_the_page()
    {
        var rules = new TaskCompletionSource<bool>();
        var (host, asking) = CreateHostWhereLoginAsksForWelcome(rules);
        using var _ = host;
        await host.Root.NavigateRouteAsync(this, "Login");

        rules.SetResult(true);
        var response = await asking();

        Assert.IsTrue(response.Success, "Expected the dialog to be opened.");
        Assert.AreEqual("Login/!Welcome", host.Root.ActualRoute.ToPath(), "Expected the dialog over the page.");
    }

    [TestMethod]
    [DataRow(1, DisplayName = "before the dialog is created")]
    [DataRow(2, DisplayName = "right before the dialog is opened")]
    public async Task A_page_must_be_the_shown_route_while_the_rules_of_a_dialog_that_it_asks_for_while_it_is_created_are_asked(int heldAsk)
    {
        var rules = new TaskCompletionSource<bool>();
        var (host, asking) = CreateHostWhereLoginAsksForWelcome(rules, heldAsk);
        using var _ = host;
        await host.Root.NavigateRouteAsync(this, "Other");
        await host.Root.NavigateRouteAsync(this, "Login");

        var shown = host.Root.ActualRoute.ToPath();
        var isWaiting = !asking().IsCompleted;
        rules.SetResult(true);
        await asking();

        Assert.IsTrue(isWaiting, "Expected the dialog to wait for the rules.");
        Assert.AreEqual("Login", shown, "Expected the page that asks for the dialog, and not the one before it.");
    }

    [TestMethod]
    public async Task A_dialog_that_a_page_asks_for_while_it_is_created_must_be_given_up_when_another_page_replaces_the_page_meanwhile()
    {
        var rules = new TaskCompletionSource<bool>();
        var (host, asking) = CreateHostWhereLoginAsksForWelcome(rules);
        using var _ = host;
        await host.Root.NavigateRouteAsync(this, "Login");
        var replaced = await host.Root.NavigateRouteAsync(this, "Other");

        rules.SetResult(true);
        var response = await asking();

        Assert.IsTrue(replaced.Success, "Expected the other page to be shown.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the dialog of the page that was replaced to be given up.");
        Assert.IsNull(host.Root.ChildNavigator, "Expected no dialog over the other page.");
        Assert.AreEqual("Other", host.Root.ActualRoute.ToPath(), "Expected the other page to stay.");
    }

    [TestMethod]
    public async Task A_dialog_that_a_page_asks_for_while_it_is_created_must_be_given_up_when_an_older_navigation_replaces_the_page()
    {
        var rules = new TaskCompletionSource<bool>();
        var (host, asking) = CreateHostWhereLoginAsksForWelcome(rules);
        using var _ = host;
        var creation = new TaskCompletionSource();
        var askForWelcome = host.Plan.Hold!;
        host.Plan.Hold = (navigator, request) => request.NameSegment.Name == "Other" ? creation.Task : askForWelcome(navigator, request);
        var slow = host.Root.NavigateRouteAsync(this, "Other").AsTask();
        await host.Root.NavigateRouteAsync(this, "Login");
        creation.SetResult();
        var replaced = await slow;

        rules.SetResult(true);
        var response = await asking();

        Assert.IsTrue(replaced.Success, "Expected the other page to be shown.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the dialog of the page that was replaced to be given up.");
        Assert.IsNull(host.Root.ChildNavigator, "Expected no dialog over the other page.");
        Assert.AreEqual("Other", host.Root.ActualRoute.ToPath(), "Expected the other page to stay.");
    }

    /// <summary>
    /// Creates a host whose page Report opens the dialog Edit while it is created.
    /// </summary>
    /// <param name="before">The route that is shown before, or <see langword="null"/> for none.</param>
    /// <param name="dialog">The route of the dialog, which has the page Name.</param>
    /// <param name="rules">Gives the answer of the rules for a route, or <see langword="null"/> for an answer at once.</param>
    /// <returns>The host and the request of the dialog, which exists once Report is created.</returns>
    private static async Task<(NavigationTestHost Host, Func<Task<NavigationResponse>> Opening)> CreateHostWhereReportOpensEdit(
        string? before,
        string dialog = "!Edit",
        Func<Routing.Route, Task<bool>?>? rules = null
    )
    {
        var host = NavigationTestHost.Create(
            (views, _, routes) =>
            {
                views.Register(new ViewMap<PageView>());
                routes.Register((v, _) => [
                    new NameSegment("Login", v[typeof(PageView)]),
                    new NameSegment("Other", v[typeof(PageView)]),
                    new NameSegment("Report", v[typeof(PageView)], new DataSegment("ReportId", null, true)),
                    new DialogSegment("Edit", v[typeof(PageView)], nested: [new NameSegment("Name", v[typeof(PageView)])])
                ]);
            },
            services => services.RemoveAll<IAuthorizationService>().AddSingleton<IAuthorizationService>(new GatedAuthorizationService(rules ?? (_ => null)))
        );
        if (before is not null) await host.Root.NavigateRouteAsync(typeof(NavigationDialogTests), before);
        Task<NavigationResponse>? opening = null;
        // The view model of a page is created before the region records the page
        host.Plan.Hold = (navigator, request) =>
        {
            if (request.NameSegment.Name == "Report") opening = navigator.NavigateRouteAsync(typeof(NavigationDialogTests), dialog).AsTask();
            return null;
        };
        return (host, () => opening!);
    }

    [TestMethod]
    [DataRow(null, DisplayName = "the first page")]
    [DataRow("Other", DisplayName = "after another page")]
    [DataRow("Report/1", DisplayName = "after the page with another value")]
    public async Task A_dialog_that_a_page_opens_while_it_is_created_must_be_over_that_page(string? before)
    {
        var (host, opening) = await CreateHostWhereReportOpensEdit(before);
        using var _ = host;
        object? given = null;
        host.Plan.DialogContent = request => given = request.Route.Data.GetValueOrDefault("ReportId");

        var response = await host.Root.NavigateRouteAsync(this, "Report/2");
        var opened = await opening();

        Assert.IsTrue(response.Success && opened.Success, "Expected the page and its dialog to be shown.");
        Assert.AreEqual("Report/2/!Edit", host.Root.ActualRoute.ToPath(), "Expected the dialog over the page that opened it.");
        Assert.AreEqual("2", given, "Expected the dialog to get the value of the page that opened it.");
        Assert.AreEqual("2", host.Root.ActualRoute.Data["ReportId"], "Expected the route to have that value.");
        Assert.AreSequenceEqual(
            before is null ? ["Report/2", "Report/2/!Edit"] : new[] { before, "Report/2", "Report/2/!Edit" },
            Paths(host),
            "Expected the page and then the dialog in the history."
        );

        Dialog(host).CloseByUser();

        Assert.AreEqual("Report/2", host.Root.ActualRoute.ToPath(), "Expected the page below the dialog.");
        Assert.AreEqual("Report/2", host.Root.Journal.Current!.Path, "Expected the history to move back to the page.");
    }

    [TestMethod]
    [DataRow(false, DisplayName = "before the page that opens the dialog is shown")]
    [DataRow(true, DisplayName = "after the page that opens the dialog is shown")]
    public async Task A_dialog_that_a_page_opens_while_it_is_created_must_show_the_page_inside_it(bool isLater)
    {
        var (host, opening) = await CreateHostWhereReportOpensEdit("Other", "!Edit/Name");
        using var _ = host;
        var creation = new TaskCompletionSource();
        var opensDialog = host.Plan.Hold!;
        host.Plan.Hold = (navigator, request) => isLater && request.NameSegment.Name == "Name" ? creation.Task : opensDialog(navigator, request);

        var response = await host.Root.NavigateRouteAsync(this, "Report/2");
        creation.SetResult();
        var opened = await opening();

        Assert.IsTrue(response.Success && opened.Success, "Expected the page, its dialog and the page in the dialog to be shown.");
        Assert.AreEqual("Report/2/!Edit/Name", host.Root.ActualRoute.ToPath(), "Expected the page in the dialog over the page that opened it.");
    }

    [TestMethod]
    public async Task A_page_in_a_dialog_that_a_page_opened_while_it_was_created_must_be_given_up_when_a_newer_page_closes_the_dialog()
    {
        var (host, opening) = await CreateHostWhereReportOpensEdit("Other", "!Edit/Name");
        using var _ = host;
        var creation = new TaskCompletionSource();
        var opensDialog = host.Plan.Hold!;
        host.Plan.Hold = (navigator, request) => request.NameSegment.Name == "Name" ? creation.Task : opensDialog(navigator, request);
        var shown = await host.Root.NavigateRouteAsync(this, "Report/2");
        var routeWithDialog = host.Root.ActualRoute.ToPath();

        var newer = await host.Root.NavigateRouteAsync(this, "Login");
        creation.SetResult();
        var response = await opening();

        Assert.IsTrue(shown.Success && newer.Success, "Expected the page and then the newer page to be shown.");
        Assert.AreEqual("Report/2/!Edit", routeWithDialog, "Expected the dialog over the page while the page inside it is created.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the page in the dialog that the newer page closed to be given up.");
        Assert.IsEmpty(OpenDialogs(host), "Expected the dialog to be closed.");
        Assert.AreEqual("Login", host.Root.ActualRoute.ToPath(), "Expected the newer page to stay.");
    }

    [TestMethod]
    public async Task A_dialog_that_a_page_opens_while_it_is_created_must_be_closed_when_the_page_fails()
    {
        var (host, opening) = await CreateHostWhereReportOpensEdit("Other");
        using var _ = host;
        host.Plan.Intercept = (_, request) => request.NameSegment.Name == "Report" ? new NavigationResult("The page cannot be created") : null;

        var response = await host.Root.NavigateRouteAsync(this, "Report/2");
        await opening();

        Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the page not to be created.");
        Assert.IsEmpty(host.Plan.Alive.OfType<FakeDialogNavigator>().Where(dialog => dialog.IsOpen), "Expected no dialog of a page that does not exist.");
        Assert.AreEqual("Other", host.Root.ActualRoute.ToPath(), "Expected the page before to stay.");
        Assert.AreSequenceEqual(new[] { "Other" }, Paths(host), "Expected the history not to change.");
    }

    [TestMethod]
    [DataRow(null, "!Edit/Name", DisplayName = "no page")]
    [DataRow("Other", "Other/!Edit/Name", DisplayName = "another page")]
    [DataRow("Report/1", "Report/1/!Edit/Name", DisplayName = "the page with another value")]
    public async Task A_dialog_of_a_page_that_fails_must_stay_over_the_page_before_when_it_refuses_to_close(string? before, string expected)
    {
        var (host, opening) = await CreateHostWhereReportOpensEdit(before, "!Edit/Name");
        using var _ = host;
        host.Plan.Intercept = (_, request) =>
        {
            if (request.NameSegment.Name != "Report") return null;
            Dialog(host).RefusesToClose = true;
            return new NavigationResult("The page cannot be created");
        };
        var changes = new List<RouteChangedEventArgs>();
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (_, e) => changes.Add(e);

        var response = await host.Root.NavigateRouteAsync(this, "Report/2");
        await opening();

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the page not to be created.");
        Assert.AreSequenceEqual(new[] { "The page cannot be created" }, failed.Errors, "Expected the reason of the page.");
        Assert.AreSequenceEqual(new[] { "Edit" }, OpenDialogs(host), "Expected the dialog that refused to stay on the screen.");
        var shown = host.Root.ActualRoute;
        Assert.AreEqual(expected, shown.ToPath(), "Expected the dialog with its page over the page that is shown.");
        Assert.AreEqual(before == "Report/1" ? "1" : "2", shown.Data["ReportId"], "Expected the value of the page that is shown, and otherwise what the dialog was opened with.");
        Assert.AreSequenceEqual(before is null ? [expected] : new[] { before, expected }, Paths(host), "Expected no page in the history that was not created.");
        Assert.AreEqual(expected, Assert.ContainsSingle(changes, "Expected one announcement.").Response!.Route.ToPath(), "Expected what is shown to be announced.");

        Dialog(host).RefusesToClose = false;
        var next = await host.Root.NavigateRouteAsync(this, "Login");

        Assert.IsTrue(next.Success, "Expected the next page to be shown.");
        Assert.IsEmpty(OpenDialogs(host), "Expected the next page to close the dialog.");
    }

    [TestMethod]
    public async Task A_dialog_of_a_page_that_fails_must_open_again_with_what_the_page_gave_for_it()
    {
        var (host, _) = await CreateHostWhereReportOpensEdit("Report/1");
        using var _ = host;
        Task<NavigationResponse>? opening = null;
        host.Plan.Hold = (navigator, request) =>
        {
            // The page gives the dialog another report than its own
            if (request.NameSegment.Name == "Report") opening = navigator.NavigateRouteAsync(this, "!Edit", NavigationData.Empty.SetItem("ReportId", "7")).AsTask();
            return null;
        };
        host.Plan.Intercept = (_, request) =>
        {
            if (request.NameSegment.Name != "Report") return null;
            Dialog(host).RefusesToClose = true;
            return new NavigationResult("The page cannot be created");
        };
        await host.Root.NavigateRouteAsync(this, "Report/2");
        await opening!;
        Dialog(host).CloseByUser();
        object? given = null;
        host.Plan.DialogContent = request => given = request.Route.Data.GetValueOrDefault("ReportId");

        var response = await host.Root.GoForwardAsync(this);

        Assert.IsTrue(response.Success, "Expected the dialog to open again.");
        Assert.AreEqual("Report/1/!Edit", host.Root.ActualRoute.ToPath(), "Expected the dialog over the page that stayed.");
        Assert.AreEqual("7", given, "Expected the value that the dialog was opened with first.");
    }

    [TestMethod]
    [DataRow(false, DisplayName = "that the page opens while it is created")]
    [DataRow(true, DisplayName = "that is opened over the page while its view loads")]
    public async Task A_dialog_must_be_closed_with_its_page_when_the_view_of_the_page_is_not_loaded(bool isOpenedLater)
    {
        var (host, opening) = await CreateHostWhereReportOpensEdit("Other");
        using var _ = host;
        var load = new TaskCompletionSource();
        host.Plan.CanClear = _ => true;
        host.Plan.Loading = segment => segment.Name == "Report" ? load.Task : null;
        if (isOpenedLater) host.Plan.Hold = null;
        var showing = host.Root.NavigateRouteAsync(this, "Report/2").AsTask();
        if (isOpenedLater) await host.Root.NavigateRouteAsync(this, "!Edit");
        else await opening();
        var dialogs = OpenDialogs(host);

        load.SetException(new TimeoutException("The view of 'Report' was not loaded."));
        var response = await showing;

        Assert.AreSequenceEqual(new[] { "Edit" }, dialogs, "Expected the dialog over the page while its view loads.");
        Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the page not to be shown.");
        Assert.IsEmpty(OpenDialogs(host), "Expected no dialog of a page that was taken back.");
        Assert.AreEqual(string.Empty, host.Root.ActualRoute.ToPath(), "Expected the region to be emptied.");
        Assert.AreSequenceEqual(new[] { "Other" }, Paths(host), "Expected no page in the history that was taken back.");
    }

    [TestMethod]
    public async Task A_page_whose_view_is_not_loaded_must_stay_under_a_dialog_that_refuses_to_close()
    {
        var (host, opening) = await CreateHostWhereReportOpensEdit("Other");
        using var _ = host;
        host.Plan.CanClear = _ => true;
        host.Plan.NeverLoads = segment => segment.Name == "Report";
        host.Plan.DialogContent = _ =>
        {
            Dialog(host).RefusesToClose = true;
            return null;
        };

        var response = await host.Root.NavigateRouteAsync(this, "Report/2");
        await opening();

        Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the page not to be loaded.");
        Assert.AreSequenceEqual(new[] { "Edit" }, OpenDialogs(host), "Expected the dialog that refused to stay on the screen.");
        Assert.AreEqual("Report/2/!Edit", host.Root.ActualRoute.ToPath(), "Expected the dialog over its page.");
        Assert.AreSequenceEqual(new[] { "Other", "Report/2", "Report/2/!Edit" }, Paths(host), "Expected the history to have what is on the screen.");

        Dialog(host).CloseByUser();

        Assert.AreEqual("Report/2", host.Root.ActualRoute.ToPath(), "Expected the page to stay.");
        Assert.AreEqual("Report/2", host.Root.Journal.Current!.Path, "Expected the history to move back to the page.");

        host.Plan.Intercept = (_, _) => new NavigationResult("The page cannot be created");
        await host.Root.NavigateRouteAsync(this, "Login");

        Assert.AreEqual("Report/2", host.Root.ActualRoute.ToPath(), "Expected nothing to take the page back any more.");
    }

    [TestMethod]
    public async Task A_page_whose_view_is_not_loaded_must_stay_under_the_dialog_of_a_page_that_fails_after_it()
    {
        var (host, opening) = await CreateHostWhereReportOpensEdit("Other");
        using var _ = host;
        var load = new TaskCompletionSource();
        var creation = new TaskCompletionSource();
        host.Plan.CanClear = _ => true;
        host.Plan.Loading = segment => segment.Name == "Login" ? load.Task : null;
        var opensDialog = host.Plan.Hold!;
        host.Plan.Hold = (navigator, request) =>
        {
            opensDialog(navigator, request);
            return request.NameSegment.Name == "Report" ? creation.Task : null;
        };
        host.Plan.Intercept = (_, request) => request.NameSegment.Name == "Report" ? new NavigationResult("The page cannot be created") : null;
        var showing = host.Root.NavigateRouteAsync(this, "Login").AsTask();
        var failing = host.Root.NavigateRouteAsync(this, "Report/2").AsTask();
        await opening();
        Dialog(host).RefusesToClose = true;
        load.SetException(new TimeoutException("The view of 'Login' was not loaded."));
        await showing;

        creation.SetResult();
        await failing;

        Assert.AreSequenceEqual(new[] { "Edit" }, OpenDialogs(host), "Expected the dialog that refused to stay on the screen.");
        Assert.AreEqual("Login/!Edit", host.Root.ActualRoute.ToPath(), "Expected the dialog over the page that the region keeps for it.");

        Dialog(host).CloseByUser();
        await host.Root.NavigateRouteAsync(this, "Report/2");

        Assert.AreEqual("Login", host.Root.ActualRoute.ToPath(), "Expected nothing to take the page back any more, also not after another page that fails.");
    }

    [TestMethod]
    public async Task Two_pages_that_are_taken_back_one_after_the_other_must_not_be_in_the_history()
    {
        var rules = new TaskCompletionSource<bool>();
        var (host, opening) = await CreateHostWhereReportOpensEdit("Other", rules: route => route.ToPath() == "Login" ? rules.Task : null);
        using var _ = host;
        var load = new TaskCompletionSource();
        host.Plan.CanClear = _ => true;
        host.Plan.Loading = segment => segment.Name == "Report" ? load.Task : null;
        host.Plan.NeverLoads = segment => segment.Name == "Login";
        var first = host.Root.NavigateRouteAsync(this, "Report/2").AsTask();
        await opening();
        // It has started before the first one ends, so the history waits for both
        var second = host.Root.NavigateRouteAsync(this, "Login").AsTask();
        load.SetException(new TimeoutException("The view of 'Report' was not loaded."));
        await first;

        rules.SetResult(true);
        await second;

        Assert.AreEqual(2, ((FakeNavigator)host.Root).ClearCount, "Expected both pages to be taken back.");
        Assert.AreEqual(string.Empty, host.Root.ActualRoute.ToPath(), "Expected the region to be empty.");
        Assert.AreSequenceEqual(new[] { "Other" }, Paths(host), "Expected neither page in the history.");
    }

    [TestMethod]
    [DataRow(false, DisplayName = "when it is shown")]
    [DataRow(true, DisplayName = "while it is created")]
    public async Task A_dialog_of_the_page_that_takes_the_place_of_one_whose_view_is_not_loaded_must_stay(bool isCreating)
    {
        var (host, opening) = await CreateHostWhereReportOpensEdit("Other");
        using var _ = host;
        var load = new TaskCompletionSource();
        var creation = new TaskCompletionSource();
        host.Plan.CanClear = _ => true;
        host.Plan.Loading = segment => segment.Name == "Login" ? load.Task : null;
        var opensDialog = host.Plan.Hold!;
        host.Plan.Hold = (navigator, request) =>
        {
            opensDialog(navigator, request);
            return isCreating && request.NameSegment.Name == "Report" ? creation.Task : null;
        };
        var failing = host.Root.NavigateRouteAsync(this, "Login").AsTask();
        var showing = host.Root.NavigateRouteAsync(this, "Report/2").AsTask();
        await opening();

        load.SetException(new TimeoutException("The view of 'Login' was not loaded."));
        await failing;
        creation.SetResult();
        var shown = await showing;

        Assert.IsTrue(shown.Success, "Expected the newer page to be shown.");
        Assert.AreSequenceEqual(new[] { "Edit" }, OpenDialogs(host), "Expected the dialog of the newer page to stay.");
        Assert.AreEqual("Report/2/!Edit", host.Root.ActualRoute.ToPath(), "Expected the newer page under its dialog.");
        Assert.AreEqual(0, ((FakeNavigator)host.Root).ClearCount, "Expected the region not to be emptied.");
        Assert.AreSequenceEqual(new[] { "Other", "Report/2", "Report/2/!Edit" }, Paths(host), "Expected the newer page with its dialog in the history.");
    }

    [TestMethod]
    [DataRow(true, DisplayName = "that the page is taken back before")]
    [DataRow(false, DisplayName = "that takes the place of the page")]
    public async Task A_page_that_is_shown_while_the_dialog_of_a_page_that_was_not_loaded_closes_must_stay(bool isTakenBackFirst)
    {
        var (host, opening) = await CreateHostWhereReportOpensEdit("Other");
        using var _ = host;
        // Both navigations close the dialog, and each can hear before the other that it is closed
        var closing = new TaskCompletionSource();
        var closingForNewer = new TaskCompletionSource();
        host.Plan.CanClear = _ => true;
        host.Plan.NeverLoads = segment => segment.Name == "Report";
        host.Plan.DialogContent = _ =>
        {
            Dialog(host).Closing = closing.Task;
            return null;
        };
        var failing = host.Root.NavigateRouteAsync(this, "Report/2").AsTask();
        await opening();
        Dialog(host).Closing = closingForNewer.Task;
        var showing = host.Root.NavigateRouteAsync(this, "Login").AsTask();

        (isTakenBackFirst ? closing : closingForNewer).SetResult();
        (isTakenBackFirst ? closingForNewer : closing).SetResult();
        await failing;
        var shown = await showing;

        Assert.IsTrue(shown.Success, "Expected the newer page to be shown.");
        Assert.IsEmpty(OpenDialogs(host), "Expected the dialog to be closed.");
        Assert.AreEqual("Login", host.Root.ActualRoute.ToPath(), "Expected the newer page to stay.");
        Assert.AreEqual(isTakenBackFirst ? 1 : 0, ((FakeNavigator)host.Root).ClearCount, "Expected the region to be emptied only before the newer page is shown.");
        Assert.AreSequenceEqual(new[] { "Other", "Login" }, Paths(host), "Expected no page in the history that was taken back.");
    }

    [TestMethod]
    [DataRow(true, DisplayName = "after the page was put back")]
    [DataRow(false, DisplayName = "before the page is put back")]
    public async Task A_page_that_is_shown_while_the_dialog_of_a_page_that_failed_closes_must_stay(bool isPutBackFirst)
    {
        var (host, opening) = await CreateHostWhereReportOpensEdit("Other");
        using var _ = host;
        // Both navigations close the dialog, and each can hear before the other that it is closed
        var closing = new TaskCompletionSource();
        var closingForNewer = new TaskCompletionSource();
        host.Plan.Intercept = (_, request) =>
        {
            if (request.NameSegment.Name != "Report") return null;
            Dialog(host).Closing = closing.Task;
            return new NavigationResult("The page cannot be created");
        };
        var failing = host.Root.NavigateRouteAsync(this, "Report/2").AsTask();
        await opening();
        var routeWhileClosing = host.Root.ActualRoute.ToPath();
        Dialog(host).Closing = closingForNewer.Task;
        var showing = host.Root.NavigateRouteAsync(this, "Login").AsTask();

        (isPutBackFirst ? closing : closingForNewer).SetResult();
        (isPutBackFirst ? closingForNewer : closing).SetResult();
        var failed = await failing;
        var shown = await showing;

        Assert.AreEqual("Report/2/!Edit", routeWhileClosing, "Expected the dialog in the route for as long as it is on the screen.");
        Assert.IsFalse(failed.Success, "Expected the page not to be created.");
        Assert.IsTrue(shown.Success, "Expected the newer page to be shown.");
        Assert.IsEmpty(OpenDialogs(host), "Expected the dialog to be closed.");
        Assert.AreEqual("Login", host.Root.ActualRoute.ToPath(), "Expected the newer page to stay.");
        Assert.AreSequenceEqual(new[] { "Other", "Login" }, Paths(host), "Expected no page in the history that was not created.");
    }

    [TestMethod]
    public async Task A_dialog_that_a_page_asks_for_while_it_is_created_must_be_given_up_when_the_page_fails()
    {
        var rules = new TaskCompletionSource<bool>();
        var (host, asking) = CreateHostWhereLoginAsksForWelcome(rules);
        using var _ = host;
        await host.Root.NavigateRouteAsync(this, "Other");
        host.Plan.Intercept = (_, request) => request.NameSegment.Name == "Login" ? new NavigationResult("The page cannot be created") : null;
        var failed = await host.Root.NavigateRouteAsync(this, "Login");

        rules.SetResult(true);
        var response = await asking();

        Assert.IsInstanceOfType<NavigationFailedResponse>(failed, "Expected the page not to be created.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the dialog of a page that does not exist to be given up.");
        Assert.AreEqual("Other", host.Root.ActualRoute.ToPath(), "Expected no dialog over the page before.");
    }

    [TestMethod]
    public async Task A_dialog_that_does_not_exist_must_not_be_found()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");

        Assert.IsFalse(host.Root.TryParseRoute("Building/b1/Menu/!Unknown", null, out _), "Expected a dialog of no region to be refused.");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Closing_a_dialog_with_its_own_buttons_must_announce_the_page_once(bool dialogsInHistory)
    {
        var (host, _) = await OpenMenuWithDialog(dialogsInHistory);
        using var _ = host;
        var seen = new List<string>();
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (s, e) => seen.Add($"{host.Root.ActualRoute.ToPath()} {host.Root.Journal.Current?.Path}");

        Dialog(host).CloseByUser();

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu Building/b1/Menu" }, seen, "Expected one announcement, with the page shown and current in the history.");
    }

    [TestMethod]
    public async Task A_dialog_without_its_optional_value_after_the_dialog_with_a_value_must_have_the_entry_of_the_page_before_its_own()
    {
        using var host = NavigationTestHost.Create((views, _, routes) =>
        {
            views.Register(new ViewMap<PageView>());
            routes.Register((v, _) => [
                new NameSegment("Second", v[typeof(PageView)], nested: [new DialogSegment("Edit", v[typeof(PageView)], new DataSegment("id", null, false))])
            ]);
        });
        await host.Root.NavigateRouteAsync(this, "Second/!Edit/5");

        await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Second/!Edit"));

        Assert.AreSequenceEqual(new[] { "Second", "Second/!Edit/5", "Second", "Second/!Edit" }, Paths(host), "Expected the entry of the page before each of its dialogs.");
    }

    [TestMethod]
    public async Task Closing_a_dialog_whose_page_waits_for_its_view_must_end_the_navigation_that_opened_it()
    {
        using var host = NavigationTestHost.Create(RegisterPageWithDialogs);
        host.Plan.Loading = segment => segment.Name == "Name" ? new TaskCompletionSource().Task : null;
        var opening = host.Root.NavigateRouteAsync(this, "Login/!Edit/Name").AsTask();

        Dialog(host).CloseByUser();
        var response = await opening.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.IsTrue(response.Success, "Expected the page below the dialog.");
    }
}
