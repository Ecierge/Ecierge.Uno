namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Tests.Doubles;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

/// <summary>
/// A navigation that stays open holds back the history and the announcements of the routes that start after it, until
/// it ends or until it has been open for longer than the options allow.
/// </summary>
[TestClass, UnitTestCategory, NavigationTestCategory]
public class StaleNavigationTests
{
    private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(10);

    public TestContext TestContext { get; set; } = null!;

    private static NavigationTestHost CreateHost(FakeTimeProvider time, TimeSpan? staleAfter = null, IAuthorizationService? rules = null)
     => TestRoutes.CreateHost(
            new BuildingServer(),
            services =>
            {
                services.AddSingleton<TimeProvider>(time);
                if (rules is not null) services.RemoveAll<IAuthorizationService>().AddSingleton(rules);
            },
            options => options with { StaleNavigationTimeout = staleAfter ?? StaleAfter });

    private static string[] Paths(NavigationTestHost host) => host.Root.Journal.Entries.Select(e => e.Path).ToArray();

    private static RouteNavigation Start(NavigationTestHost host)
     => host.Services.GetRequiredService<IRouteUpdater>().StartNavigation(host.Root, HistoryMode.Push, NavigationMode.New);

    private static NavigationResponse Success(NavigationTestHost host) => new NavigationSuccessfulResponse(host.Root.ActualRoute, host.Root);

    [TestMethod]
    public async Task A_navigation_that_never_ends_must_not_hold_back_the_routes_that_start_after_it_is_stale()
    {
        var time = new FakeTimeProvider();
        using var host = CreateHost(time);
        var announced = 0;
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (_, _) => announced++;
        _ = Start(host);
        time.Advance(StaleAfter + TimeSpan.FromSeconds(1));

        await host.Root.NavigateRouteAsync(this, "Login");

        Assert.AreSequenceEqual(new[] { "Login" }, Paths(host), "Expected the route to be recorded although an earlier navigation never ended.");
        Assert.AreEqual(1, announced, "Expected the route to be announced.");
    }

    [TestMethod]
    public async Task A_navigation_that_is_open_for_less_than_the_time_must_hold_back_the_routes_that_start_after_it()
    {
        var time = new FakeTimeProvider();
        using var host = CreateHost(time);
        var announced = 0;
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (_, _) => announced++;
        var slow = Start(host);
        time.Advance(StaleAfter - TimeSpan.FromSeconds(1));

        await host.Root.NavigateRouteAsync(this, "Login");
        Assert.IsEmpty(host.Root.Journal.Entries, "Expected nothing to be recorded while the earlier navigation is open.");
        Assert.AreEqual(0, announced, "Expected nothing to be announced while the earlier navigation is open.");
        await slow.CompleteAsync(Success(host));

        Assert.AreSequenceEqual(new[] { "Login" }, Paths(host), "Expected the route to be recorded when the earlier navigation has ended.");
        Assert.AreEqual(1, announced, "Expected one announcement for both navigations.");
    }

    [TestMethod]
    public async Task A_navigation_must_never_become_stale_when_the_time_is_infinite()
    {
        var time = new FakeTimeProvider();
        using var host = CreateHost(time, Timeout.InfiniteTimeSpan);
        _ = Start(host);
        time.Advance(TimeSpan.FromDays(1));

        await host.Root.NavigateRouteAsync(this, "Login");

        Assert.IsEmpty(host.Root.Journal.Entries, "Expected an infinite time to wait for the navigation that is open.");
    }

    [TestMethod]
    public async Task A_stale_navigation_that_ends_late_must_be_announced_when_no_other_navigation_is_open()
    {
        var time = new FakeTimeProvider();
        using var host = CreateHost(time);
        var announced = 0;
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (_, _) => announced++;
        var slow = Start(host);
        time.Advance(StaleAfter + TimeSpan.FromSeconds(1));
        await host.Root.NavigateRouteAsync(this, "Login");
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");

        await slow.CompleteAsync(Success(host));

        Assert.AreEqual(3, announced, "Expected the late end to be announced as the state of the window.");
        Assert.AreSequenceEqual(new[] { "Login", "Building/b1/Menu" }, Paths(host), "Expected the late end not to add an entry for the page that is shown already.");
    }

    [TestMethod]
    public async Task A_stale_reset_that_fails_late_must_not_clear_the_history_of_the_routes_after_it()
    {
        var time = new FakeTimeProvider();
        using var host = CreateHost(time);
        var slow = host.Services.GetRequiredService<IRouteUpdater>().StartNavigation(host.Root, HistoryMode.Reset, NavigationMode.New);
        time.Advance(StaleAfter + TimeSpan.FromSeconds(1));
        await host.Root.NavigateRouteAsync(this, "Login");
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");

        await slow.CompleteAsync(new NavigationFailedResponse(host.Root.ActualRoute, host.Root));

        Assert.AreSequenceEqual(new[] { "Login", "Building/b1/Menu" }, Paths(host), "Expected a reset that failed to record nothing.");
    }

    [TestMethod]
    public async Task A_reset_that_waits_for_a_navigation_that_becomes_stale_must_clear_the_history()
    {
        var time = new FakeTimeProvider();
        using var host = CreateHost(time);
        await host.Root.NavigateRouteAsync(this, "Login");
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var reset = host.Services.GetRequiredService<IRouteUpdater>().StartNavigation(host.Root, HistoryMode.Reset, NavigationMode.New);
        _ = Start(host);
        await reset.CompleteAsync(Success(host));
        time.Advance(StaleAfter + TimeSpan.FromSeconds(1));

        await host.Root.NavigateRouteAsync(this, "Login");

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu", "Login" }, Paths(host), "Expected nothing from before the page that the reset left.");
    }

    [TestMethod]
    public async Task A_stale_navigation_that_ends_late_must_not_be_announced_while_another_navigation_is_open()
    {
        var time = new FakeTimeProvider();
        using var host = CreateHost(time);
        var announced = 0;
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (_, _) => announced++;
        var slow = Start(host);
        time.Advance(StaleAfter + TimeSpan.FromSeconds(1));
        var current = Start(host);

        await slow.CompleteAsync(Success(host));
        Assert.AreEqual(0, announced, "Expected the late end to wait for the navigation that is open.");
        await current.CompleteAsync(Success(host));

        Assert.AreEqual(1, announced, "Expected the navigation that was open to be announced when it ended.");
    }

    [TestMethod]
    public async Task A_stale_navigation_that_going_back_gave_up_must_not_be_announced_when_it_ends_late()
    {
        var time = new FakeTimeProvider();
        using var host = CreateHost(time);
        await host.Root.NavigateRouteAsync(this, "Login");
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var slow = Start(host);
        time.Advance(StaleAfter + TimeSpan.FromSeconds(1));
        await host.Root.GoBackAsync(this);
        var announced = 0;
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (_, _) => announced++;

        await slow.CompleteAsync(Success(host));

        Assert.IsTrue(slow.IsSuperseded, "Expected going back to give up the navigation that nobody waits for any more.");
        Assert.AreEqual(0, announced, "Expected the navigation that was given up not to be announced.");
    }

    [TestMethod]
    public async Task The_history_must_not_follow_a_stale_navigation_while_a_younger_one_is_open()
    {
        var time = new FakeTimeProvider();
        using var host = CreateHost(time);
        _ = host.Services.GetRequiredService<IRouteUpdater>().StartNavigation(host.Root, HistoryMode.Skip, NavigationMode.New);
        time.Advance(StaleAfter - TimeSpan.FromSeconds(1));
        var younger = Start(host);
        time.Advance(TimeSpan.FromSeconds(2));

        await host.Root.NavigateRouteAsync(this, "Login");
        await younger.CompleteAsync(Success(host));

        Assert.AreSequenceEqual(new[] { "Login" }, Paths(host), "Expected the oldest navigation that is still waited for to decide what happens to the history.");
    }

    [TestMethod]
    public async Task A_stale_navigation_that_skips_the_history_must_not_record_its_page_when_it_ends_after_a_shown_route_was_recorded()
    {
        var time = new FakeTimeProvider();
        var rules = new TaskCompletionSource<bool>();
        var isHeld = false;
        // The rules of the page hold the navigation before it changes a region
        using var host = CreateHost(time, rules: new GatedAuthorizationService(route => isHeld && route.ToPath().EndsWith("Assets") ? rules.Task : null));
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        isHeld = true;
        var slow = host.Root.NavigateRouteAsync(this, "Building/b1/Assets", historyMode: HistoryMode.Skip).AsTask();
        time.Advance(StaleAfter + TimeSpan.FromSeconds(1));
        // A move to an entry that the history has dropped records the page that it shows as a new one
        var move = host.Services.GetRequiredService<IRouteUpdater>().StartNavigation(host.Root, HistoryMode.Skip, NavigationMode.Back);
        move.RecordShownRoute();
        await move.CompleteAsync(Success(host));
        var recorded = Paths(host);

        rules.SetResult(true);
        var response = await slow.WaitAsync(TimeSpan.FromSeconds(5), TestContext.CancellationToken);

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu" }, recorded, "Expected the move to record the page that it shows, which has an entry already.");
        Assert.IsTrue(response.Success, "Expected the page that was held to be shown.");
        Assert.AreEqual("Building/b1/Assets", host.Root.ActualRoute.ToPath(), "Expected the page that was held.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Menu" }, Paths(host), "Expected the navigation that skips the history not to record its page: the move had recorded what it had to before the navigation ended.");
    }

    [TestMethod]
    public async Task An_end_that_is_reported_twice_must_count_as_one_end()
    {
        var time = new FakeTimeProvider();
        using var host = CreateHost(time);
        var announced = 0;
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (_, _) => announced++;
        var navigation = Start(host);

        await navigation.CompleteAsync(Success(host));
        await navigation.CompleteAsync(Success(host));
        await host.Root.NavigateRouteAsync(this, "Login");

        Assert.AreSequenceEqual(new[] { "Login" }, Paths(host), "Expected the next navigation to be recorded.");
        Assert.AreEqual(2, announced, "Expected one announcement for the navigation and one for the next, none for the repeated end.");
    }

    [TestMethod]
    public async Task A_page_that_was_shown_while_a_navigation_never_ended_must_stay_in_the_history()
    {
        var time = new FakeTimeProvider();
        using var host = CreateHost(time);
        _ = Start(host);
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        time.Advance(StaleAfter + TimeSpan.FromSeconds(1));

        await host.Root.NavigateRouteAsync(this, "Login");

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu", "Login" }, Paths(host), "Expected the page that the user left to be an entry, as it was shown.");
    }

    [TestMethod]
    public async Task A_stale_navigation_that_ends_late_must_be_recorded_with_its_page()
    {
        var time = new FakeTimeProvider();
        var rules = new TaskCompletionSource<bool>();
        var isHeld = false;
        using var host = CreateHost(time, rules: new GatedAuthorizationService(route => isHeld && route.ToPath().EndsWith("Assets") ? rules.Task : null));
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        isHeld = true;
        var slow = host.Root.NavigateRouteAsync(this, "Building/b1/Assets").AsTask();
        time.Advance(StaleAfter + TimeSpan.FromSeconds(1));
        await Start(host).CompleteAsync(Success(host));

        rules.SetResult(true);
        await slow.WaitAsync(TimeSpan.FromSeconds(5), TestContext.CancellationToken);

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu", "Building/b1/Assets" }, Paths(host), "Expected the page that was shown late to get an entry.");
    }
}
