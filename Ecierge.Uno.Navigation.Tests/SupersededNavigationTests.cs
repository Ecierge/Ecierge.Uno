namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Tests.Doubles;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

/// <summary>
/// Going back or forward while pages are still opening gives those navigations up.
/// </summary>
[TestClass, UnitTestCategory, NavigationTestCategory]
public class SupersededNavigationTests
{
    public TestContext TestContext { get; set; } = null!;

    private static string[] Paths(NavigationTestHost host) => host.Root.Journal.Entries.Select(e => e.Path).ToArray();

    [TestMethod]
    [DataRow(false, DisplayName = "the load succeeds")]
    [DataRow(true, DisplayName = "the load fails")]
    public async Task Going_back_while_a_page_loads_must_give_that_navigation_up(bool loadFails)
    {
        var (host, slow) = TestRoutes.CreateHostWithSlowBuilding();
        using var _ = host;
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        await host.Root.NavigateRouteAsync(this, "Login");
        var pending = host.Root.NavigateRouteAsync(this, "Building/b2/Menu").AsTask();
        var failures = new List<NavigationFailedResponse>();
        host.Status.NavigationFailed += (_, failed) => failures.Add(failed);
        var announced = new List<string>();
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (_, _) => announced.Add(host.Root.ActualRoute.ToPath());

        var back = await host.Root.GoBackAsync(this);
        var pagesAfterBack = host.Plan.Navigated.Count;
        if (loadFails) slow.SetException(new HttpRequestException("The server is down"));
        else slow.SetResult(new Building("b2", "Hall"));
        var response = await pending;

        Assert.IsTrue(back.Success, "Expected the previous page to be shown.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation that was left to be given up.");
        Assert.HasCount(pagesAfterBack, host.Plan.Navigated, "Expected no page to be created after the move.");
        Assert.IsEmpty(failures, "Expected no error about a page that the user left.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Menu" }, announced, "Expected the move to be announced and nothing else.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Menu", "Login" }, Paths(host), "Expected the page that was left not to be recorded.");
        Assert.AreEqual(0, host.Root.Journal.CurrentIndex, "Expected the position to be where the move went.");
    }

    [TestMethod]
    [DataRow("Building", DisplayName = "the view of the page with the region")]
    [DataRow("Menu", DisplayName = "the view of the page in the region")]
    public async Task Going_back_while_the_view_of_a_page_loads_must_give_that_navigation_up(string held)
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        await host.Root.NavigateRouteAsync(this, "Login");
        var load = new TaskCompletionSource();
        var isHeld = 1;
        // Only the view of the navigation that is left is held: the page that the user goes back to loads at once
        host.Plan.Loading = segment => segment.Name == held && Interlocked.Exchange(ref isHeld, 0) == 1 ? load.Task : null;
        var pending = host.Root.NavigateRouteAsync(this, "Building/b2/Menu").AsTask();

        var back = await host.Root.GoBackAsync(this);
        var response = await pending.WaitAsync(TimeSpan.FromSeconds(5), TestContext.CancellationToken);

        Assert.IsTrue(back.Success, "Expected the previous page to be shown.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation whose view the user did not wait for to be given up.");
        Assert.AreEqual("Building/b1/Menu", host.Root.ActualRoute.ToPath(), "Expected the page that the user went back to.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Menu", "Login" }, Paths(host), "Expected the page that was left not to be recorded.");
    }
    [TestMethod]
    public async Task A_region_that_waits_to_be_emptied_must_keep_the_page_of_a_later_move()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var layout = (FakeNavigator)host.Root.ChildNavigator!;
        host.Root.Journal.Record(host.Root.Journal.Current!.Route.Take(2), HistoryMode.Replace);
        await layout.NavigateRouteAsync(this, "Assets");
        await layout.NavigateRouteAsync(this, "Menu");
        await layout.GoBackAsync(this);
        var queue = new TaskCompletionSource();
        host.Services.GetRequiredService<ImmediateDispatcher>().HoldNextAction = queue.Task;
        var back = layout.GoBackAsync(this).AsTask();

        var forward = await layout.GoForwardAsync(this);
        queue.SetResult();
        var response = await back;

        Assert.IsTrue(forward.Success, "Expected the later move to show its page.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the earlier move to be given up.");
        Assert.AreEqual(0, layout.ClearCount, "Expected the region not to be emptied after the later move.");
        Assert.AreEqual("Building/b1/Menu", host.Root.ActualRoute.ToPath(), "Expected the page of the later move.");
        Assert.AreEqual("Building/b1/Menu", host.Root.Journal.Current!.Path, "Expected the entry of the page that is shown.");
    }

    [TestMethod]
    public async Task A_follower_of_a_superseded_navigation_that_fails_must_not_hold_the_history_back()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        var updater = host.Services.GetRequiredService<IRouteUpdater>();
        var first = updater.StartNavigation(host.Root, HistoryMode.Push, NavigationMode.New);
        using var follower = first.Superseded.Register(() => throw new InvalidOperationException("The browser refused"));
        var announced = 0;
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (_, _) => announced++;

        var move = updater.StartNavigation(host.Root, HistoryMode.Skip, NavigationMode.Back, supersedes: true);
        await move.CompleteAsync(new NavigationSuccessfulResponse(host.Root.ActualRoute, host.Root));

        Assert.AreEqual(1, announced, "Expected the move to start, end and be announced.");
    }

    [TestMethod]
    public async Task A_move_that_a_later_move_superseded_must_not_move_the_position()
    {
        var (host, slow) = TestRoutes.CreateHostWithSlowBuilding();
        using var _ = host;
        // An entry whose building is not loaded yet, so that going back to it takes time
        host.Root.Journal.Record(host.Root.ParseRoute("Building/b2/Menu"), HistoryMode.Push);
        await host.Root.NavigateRouteAsync(this, "Login");
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        await host.Root.GoBackAsync(this);
        var back = host.Root.GoBackAsync(this).AsTask();

        var forward = await host.Root.GoForwardAsync(this);
        slow.SetResult(new Building("b2", "Hall"));
        var response = await back;

        Assert.IsTrue(forward.Success, "Expected the later move to show its page.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the earlier move to be given up.");
        Assert.AreEqual(2, host.Root.Journal.CurrentIndex, "Expected the position of the later move.");
        Assert.AreEqual("Building/b1/Menu", host.Root.ActualRoute.ToPath(), "Expected the page of the later move.");
    }

    [TestMethod]
    public async Task Going_back_while_the_rules_refuse_the_route_must_give_the_navigation_up()
    {
        var rules = new TaskCompletionSource<bool>();
        var isHeld = false;
        using var host = TestRoutes.CreateHost(
            new BuildingServer(),
            services => services
                .RemoveAll<IAuthorizationService>()
                .AddSingleton<IAuthorizationService>(new GatedAuthorizationService(route => isHeld && route.ToPath() == "Building/b1" ? rules.Task : null)));
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, "Login");
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        isHeld = true;
        var pending = host.Root.NavigateToAsync(this, host.Root.ActualRoute.Take(2)).AsTask();

        await host.Root.GoBackAsync(this);
        rules.SetResult(false);
        var response = await pending;

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected no refusal of a route that the user left.");
    }

    [TestMethod]
    public async Task A_move_of_the_browser_that_a_later_move_superseded_must_say_so_once_and_not_move_the_position()
    {
        var (host, slow) = TestRoutes.CreateHostWithSlowBuilding();
        using var _ = host;
        // An entry whose building is not loaded yet, so that going back to it takes time
        host.Root.Journal.Record(host.Root.ParseRoute("Building/b2/Menu"), HistoryMode.Push);
        await host.Root.NavigateRouteAsync(this, "Login");
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var moves = new List<JournalChangedEventArgs?>();
        var givenUp = 0;
        var browser = new RootHistoryNavigation(host.Root)
            .ShowEntryAsync(host.Root.Journal.Entries[0], NavigationMode.Back, moves.Add, () => givenUp++)
            .AsTask();

        await host.Root.GoBackAsync(this);
        var givenUpWhenTheLaterMoveEnded = givenUp;
        slow.SetResult(new Building("b2", "Hall"));
        var isShown = await browser;

        Assert.AreEqual(1, givenUpWhenTheLaterMoveEnded, "Expected the browser to hear of the later move while the page still loads.");
        Assert.AreEqual(1, givenUp, "Expected it to hear of the later move once.");
        Assert.IsFalse(isShown, "Expected the page that was left not to be reported as shown.");
        Assert.IsEmpty(moves, "Expected no move of the history to be announced.");
        Assert.AreEqual(1, host.Root.Journal.CurrentIndex, "Expected the position of the later move.");
    }

    [TestMethod]
    public async Task A_later_move_that_the_history_starts_must_find_the_position_where_the_browser_is()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        await host.Root.NavigateRouteAsync(this, "Login");
        await host.Root.NavigateRouteAsync(this, "Building/b1/Assets");
        var journal = host.Root.Journal;
        var isGivenUp = false;
        Task<NavigationResponse>? later = null;

        var isShown = await new RootHistoryNavigation(host.Root).ShowEntryAsync(
            journal.Entries[1],
            NavigationMode.Back,
            moved =>
            {
                journal.Announce(moved);
                later = host.Root.GoBackAsync(this).AsTask();
            },
            () => isGivenUp = true
        );
        var response = await later!;

        Assert.IsTrue(isShown, "Expected the page of the browser to have been shown.");
        Assert.IsTrue(response.Success, "Expected the later move to show its page.");
        Assert.IsFalse(isGivenUp, "Expected the move that had reached its entry not to be given up.");
        Assert.AreEqual(0, journal.CurrentIndex, "Expected the later move to start from the entry of the browser and to keep its position.");
        Assert.AreEqual("Building/b1/Menu", host.Root.ActualRoute.ToPath(), "Expected the page of the later move.");
    }
}
