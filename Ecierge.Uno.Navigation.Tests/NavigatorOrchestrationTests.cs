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
}
