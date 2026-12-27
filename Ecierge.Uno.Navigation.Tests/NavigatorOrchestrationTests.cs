namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Tests.Doubles;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

[TestClass, UnitTestCategory, NavigationTestCategory]
public class NavigatorOrchestrationTests
{
    private static NavigationTestHost CreateHost()
     => NavigationTestHost.Create((views, data, routes) =>
            routes.Register((v, d) => [
                new NameSegment("A", nested: [new NameSegment("B"), new NameSegment("C")]),
                new NameSegment("X")
            ]));

    [TestMethod]
    public async Task A_route_of_two_segments_must_be_navigated_through_two_navigators_in_order()
    {
        using var host = CreateHost();

        var response = await host.Root.NavigateRouteAsync(this, "A/B");

        Assert.IsTrue(response.Success, "Expected the route to be navigated.");
        Assert.AreEqual("A", Assert.ContainsSingle(host.Root.Requests).NameSegment.Name, "Expected the root navigator to navigate the first segment.");
        var child = host.Root.ChildNavigator as FakeNavigator;
        Assert.IsNotNull(child, "Expected the view of the first segment to have attached a region.");
        Assert.AreEqual("B", Assert.ContainsSingle(child.Requests).NameSegment.Name, "Expected the child navigator to navigate the second segment.");
        Assert.AreEqual("A/B", host.Root.ActualRoute.ToPath(), "Expected the leaf navigator to hold the whole route.");
    }

    [TestMethod]
    public async Task A_denied_route_must_not_reach_the_navigator()
    {
        using var host = NavigationTestHost.Create(
            (views, data, routes) => routes.Register((v, d) => [new NameSegment("A")]),
            services =>
            {
                // One service that allows a route is enough, so the one that allows everything has to go
                services.RemoveAll<IAuthorizationService>();
                services.AddSingleton<IAuthorizationService>(new PredicateAuthorizationService(route => false, "No access"));
            });

        var response = await host.Root.NavigateRouteAsync(this, "A");

        Assert.IsFalse(response.Success, "Expected a denied route to fail.");
        Assert.IsInstanceOfType<NavigationDeniedResponse>(response, "Expected the response to tell that the rules refused the route.");
        Assert.IsEmpty(host.Root.Requests, "Expected the navigator not to be asked to show a denied segment.");
    }

    [TestMethod]
    public async Task A_later_page_that_fails_in_a_navigation_below_the_root_must_give_the_route_from_the_root()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var layout = (FakeNavigator)host.Root.ChildNavigator!;
        host.Plan.Intercept = (_, request) => request.NameSegment.Name == "Floors" ? new NavigationResult("The page cannot be shown") : null;

        var response = await layout.NavigateRouteAsync(this, "Details/Floors");

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the second page to fail.");
        Assert.AreEqual("Building/b1/Details/Floors", failed.Route.ToPath(), "Expected the route from the root to the page that failed.");
        Assert.AreEqual("Building/b1/Details", host.Root.ActualRoute.ToPath(), "Expected the first page to stay on the screen.");
        Assert.AreEqual("Building/b1/Details", host.Root.Journal.Current!.Path, "Expected the history at the page that is shown.");
    }

    private sealed class ScopedProbe : IDisposable
    {
        public bool IsDisposed { get; private set; }

        public void Dispose() => IsDisposed = true;
    }

    private sealed class FailingNavigator : Navigator
    {
        public FailingNavigator(IServiceProvider serviceProvider, ScopedProbe probe, List<ScopedProbe> probes) : base(serviceProvider)
        {
            probes.Add(probe);
            throw new InvalidOperationException("The navigator cannot be built.");
        }

        protected override ValueTask<NavigationResult> NavigateCoreAsync(NavigationRequest request) => throw new NotSupportedException();
    }

    private sealed class JournalReadingNavigator : Navigator
    {
        public JournalReadingNavigator(IServiceProvider serviceProvider) : base(serviceProvider) => JournalAtConstruction = Journal;

        public NavigationJournal JournalAtConstruction { get; }

        protected override ValueTask<NavigationResult> NavigateCoreAsync(NavigationRequest request) => new(new NavigationResult(request));
    }

    [TestMethod]
    public void A_region_whose_navigator_cannot_be_built_must_dispose_its_services()
    {
        var probes = new List<ScopedProbe>();
        using var host = TestRoutes.CreateHost(
            new BuildingServer(),
            services => services.AddSingleton(probes).AddScoped<ScopedProbe>().AddScoped<FailingNavigator>());
        var login = host.Services.GetRequiredService<IRouteRegistry>().RootSegment[TestRoutes.Login];

        Assert.ThrowsExactly<InvalidOperationException>(
            () => host.RootScope.CreateScope(host.Root, login, typeof(FailingNavigator)),
            "Expected the failure of the navigator.");

        Assert.IsTrue(Assert.ContainsSingle(probes).IsDisposed, "Expected the services of the region that was not built to be disposed.");
    }

    [TestMethod]
    public void The_root_navigator_must_reach_the_history_while_it_is_constructed()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer(), services => services.AddScoped<JournalReadingNavigator>());

        var scope = NavigationScope.CreateRoot(
            host.Services.CreateScope(),
            host.Services.GetRequiredService<ImmediateDispatcher>(),
            host.Services.GetRequiredService<IRouteRegistry>().RootSegment,
            typeof(JournalReadingNavigator));

        var navigator = (JournalReadingNavigator)scope.Region.Navigator;
        Assert.AreSame(navigator.Journal, navigator.JournalAtConstruction, "Expected a navigator to see the history of its window while it is built.");
    }

    [TestMethod]
    public async Task A_skipped_navigation_must_keep_the_route_of_the_child_region()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Building/b1/Details/Floors");
        var layout = (FakeNavigator)host.Root.ChildNavigator!;
        host.Plan.Intercept = (navigator, request) => navigator == layout ? new NavigationResult(request, isSkipped: true) : null;
        var details = host.Services.GetRequiredService<IRouteRegistry>().RootSegment[TestRoutes.Building]
            .DataSegment!.Nested.Single(segment => segment.Name == "Details");

        var response = await layout.NavigateRouteAsync(this, Routing.Route.Empty.Add(details));

        Assert.IsTrue(response.Success, "Expected selecting the page that is shown to succeed.");
        Assert.AreEqual("Building/b1/Details/Floors", host.Root.ActualRoute.ToPath(), "Expected the route to keep the tab that is shown below the page.");
        Assert.AreEqual("Building/b1/Details/Floors", host.Root.Journal.Current!.Path, "Expected the history to keep it too.");
    }

    [TestMethod]
    public async Task A_page_that_throws_in_a_navigation_below_the_root_must_be_announced_with_the_route_from_the_root()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        host.Plan.Intercept = (_, _) => throw new InvalidOperationException("The page cannot be created");
        NavigationFailedResponse? announced = null;
        host.Status.NavigationFailed += (_, failed) => announced = failed;

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(async () => await host.Root.ChildNavigator!.NavigateRouteAsync(this, "Assets"));

        Assert.AreEqual("Building/b1/Assets", announced!.Route.ToPath(), "Expected the route from the root.");
    }
}
