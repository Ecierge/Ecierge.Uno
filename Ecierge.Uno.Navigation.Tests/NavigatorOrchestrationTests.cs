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
    public async Task A_region_that_a_page_attaches_while_a_newer_page_is_created_must_follow_its_own_page()
    {
        using var host = CreateHost();
        host.Plan.ChildNavigatorType = _ => null;
        await host.Root.NavigateRouteAsync(this, "A");
        var creation = new TaskCompletionSource();
        host.Plan.Hold = (_, request) => request.NameSegment.Name == "X" ? creation.Task : null;
        var newer = host.Root.NavigateRouteAsync(this, "X").AsTask();
        host.Plan.ChildNavigatorType = _ => typeof(FakeNavigator);

        var region = host.Root.AttachRegion();
        var route = region.Route.ToPath();
        creation.SetResult();
        await newer;

        Assert.AreEqual("A", route, "Expected the route of the page that the region is in.");
        Assert.AreEqual("X", host.Root.ActualRoute.ToPath(), "Expected the newer page in the end.");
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
    public async Task A_view_that_is_not_loaded_must_fail_the_navigation_before_the_segments_below_it()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        host.Plan.NeverLoads = segment => segment.Name == "Details";
        host.Plan.CanClear = _ => true;

        var response = await host.Root.NavigateRouteAsync(this, "Building/b1/Details/Floors");

        var failed = response as NavigationFailedResponse;
        Assert.IsNotNull(failed, "Expected the navigation to fail.");
        Assert.ContainsSingle(failed.Errors, "Expected the reason to be told.");
        Assert.DoesNotContain(request => request.Request.NameSegment.Name == "Floors", host.Plan.Navigated, "Expected the segment below not to be shown in place of the page.");
        Assert.AreEqual("Building/b1", Assert.ContainsSingle(host.Root.Journal.Entries, "Expected one entry.").Path, "Expected the history not to keep a page that was not shown.");
    }

    [TestMethod]
    public async Task A_view_that_is_not_loaded_in_time_must_not_remove_the_page_that_replaced_it()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        var load = new TaskCompletionSource();
        host.Plan.Loading = segment => segment.Name == "Login" ? load.Task : null;
        var failures = new List<NavigationFailedResponse>();
        host.Status.NavigationFailed += (_, failed) => failures.Add(failed);
        var overtaken = host.Root.NavigateRouteAsync(this, "Login").AsTask();
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");

        load.SetException(new TimeoutException("The view of 'Login' was not loaded."));
        var response = await overtaken;

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation whose page was replaced to be given up.");
        Assert.IsEmpty(failures, "Expected no error about a page that the user left.");
        Assert.AreEqual("Building/b1/Menu", host.Root.ActualRoute.ToPath(), "Expected the page of the newer navigation to stay.");
        Assert.AreEqual("Building/b1/Menu", host.Root.Journal.Current?.Path, "Expected the history to keep the page that is shown.");
    }

    [TestMethod]
    [DataRow(false, "Building/b1/Assets", DisplayName = "by another page of its region")]
    [DataRow(true, "Building/b1", DisplayName = "by a move that empties its region")]
    public async Task A_page_below_another_that_is_replaced_before_its_view_fails_to_load_must_give_the_navigation_up(
        bool isEmptied,
        string shown
    )
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        host.Plan.CanClear = _ => true;
        var load = new TaskCompletionSource();
        host.Plan.Loading = segment => segment.Name == "Menu" ? load.Task : null;
        var failures = new List<NavigationFailedResponse>();
        host.Status.NavigationFailed += (_, failed) => failures.Add(failed);
        var overtaken = host.Root.NavigateRouteAsync(this, "Building/b1/Menu").AsTask();
        var newer = isEmptied
            ? await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Building/b1").Take(2))
            : await host.Root.ChildNavigator!.NavigateLocalSegmentAsync(this, "Assets");

        load.SetException(new TimeoutException("The view of 'Menu' was not loaded."));
        var response = await overtaken;

        Assert.IsTrue(newer.Success, "Expected the newer navigation to take the region over.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation whose page was replaced to be given up.");
        Assert.IsEmpty(failures, "Expected no error about a page that the user left.");
        Assert.AreEqual(shown, host.Root.ActualRoute.ToPath(), "Expected what the newer navigation shows to stay.");
    }

    [TestMethod]
    public async Task A_view_that_is_not_loaded_in_time_must_not_remove_a_page_that_is_shown_while_its_removal_waits()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        host.Plan.CanClear = _ => true;
        var load = new TaskCompletionSource();
        host.Plan.Loading = segment => segment.Name == "Login" ? load.Task : null;
        var overtaken = host.Root.NavigateRouteAsync(this, "Login").AsTask();
        var queue = new TaskCompletionSource();
        var dispatcher = host.Services.GetRequiredService<ImmediateDispatcher>();
        dispatcher.HoldNextAction = queue.Task;
        // The wait ends on another thread, so the removal of the page waits for the thread of the user interface
        dispatcher.HasThreadAccess = false;
        load.SetException(new TimeoutException("The view of 'Login' was not loaded."));
        dispatcher.HasThreadAccess = true;
        var isWaiting = dispatcher.HoldNextAction is null && !overtaken.IsCompleted;

        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        queue.SetResult();
        await overtaken;

        Assert.IsTrue(isWaiting, "Expected the removal of the page to wait.");
        Assert.AreEqual("Building/b1/Menu", host.Root.ActualRoute.ToPath(), "Expected the page of the newer navigation to stay.");
        Assert.AreEqual(0, ((FakeNavigator)host.Root).ClearCount, "Expected the region not to be emptied after the newer page was shown.");
    }

    [TestMethod]
    public async Task A_view_that_is_not_loaded_in_time_must_be_forgotten_when_the_newer_navigation_does_not_happen()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        // The region takes the view that was not loaded out
        host.Plan.CanClear = _ => true;
        var load = new TaskCompletionSource();
        var creation = new TaskCompletionSource();
        host.Plan.Loading = segment => segment.Name == "Login" ? load.Task : null;
        host.Plan.Hold = (_, request) => request.NameSegment.Name == TestRoutes.Building ? creation.Task : null;
        host.Plan.Intercept = (_, request) => request.NameSegment.Name == TestRoutes.Building ? new NavigationResult("No building") : null;
        var overtaken = host.Root.NavigateRouteAsync(this, "Login").AsTask();
        var refused = host.Root.NavigateRouteAsync(this, "Building/b1/Menu").AsTask();

        load.SetException(new TimeoutException("The view of 'Login' was not loaded."));
        await overtaken;
        creation.SetResult();
        await refused;

        Assert.AreEqual(string.Empty, host.Root.ActualRoute.ToPath(), "Expected the page whose view was not loaded not to count as shown.");
    }

    [TestMethod]
    public async Task A_view_that_is_not_loaded_must_keep_the_entity_of_the_scope()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer(), services => services.AddInheritedScopedInstance<Building>());
        var provider = host.RootScope.ServiceProvider;
        var shown = new Building("b1", "Hall");
        provider.SetScopedInstance(shown);
        host.Plan.NeverLoads = segment => segment.Name == TestRoutes.Building;
        // The region takes the view that was not loaded out
        host.Plan.CanClear = _ => true;

        await host.Root.NavigateRouteAsync(this, "Building/b2/Menu");

        Assert.AreSame(shown, provider.GetInstance<Building>(), "Expected the page that stays to keep its building.");
    }

    [TestMethod]
    public async Task A_view_that_is_not_loaded_and_that_its_region_cannot_take_out_must_keep_its_route_and_its_entity()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer(), services => services.AddInheritedScopedInstance<Building>());
        var provider = host.RootScope.ServiceProvider;
        provider.SetScopedInstance(new Building("b1", "Hall"));
        host.Plan.NeverLoads = segment => segment.Name == TestRoutes.Building;
        // The view stays in the region, which shows it if it is loaded later
        host.Plan.CanClear = _ => false;

        var response = await host.Root.NavigateRouteAsync(this, "Building/b2/Menu", NavigationData.Empty.SetItem(TestRoutes.BuildingData, new Building("b2", "Annex")));

        Assert.IsFalse(response.Success, "Expected the navigation to fail, as the view was not loaded.");
        Assert.AreEqual(TestRoutes.Building, ((FakeNavigator)host.Root).NavigatedName, "Expected the view to stay in the region.");
        Assert.AreEqual("b2", provider.GetInstance<Building>()?.Id, "Expected the building of the view that stays in the region.");
        Assert.AreEqual("Building/b2", host.Root.Route.ToPath(), "Expected the route of the view that stays in the region.");
    }

    [TestMethod]
    [DataRow("Details", DisplayName = "A page whose region did not attach")]
    [DataRow("Floors", DisplayName = "The last page")]
    public async Task A_page_that_was_not_loaded_must_be_shown_when_the_navigation_is_repeated(string neverLoaded)
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        // The region takes the view that was not loaded out
        host.Plan.CanClear = _ => true;
        host.Plan.NeverLoads = segment => segment.Name == neverLoaded;
        var failed = await host.Root.NavigateRouteAsync(this, "Building/b1/Details/Floors") as NavigationFailedResponse;
        Assert.IsNotNull(failed?.Retry, "Expected the navigation to fail and to offer a repeat.");
        host.Plan.NeverLoads = _ => false;
        host.Plan.Navigated.Clear();

        var response = await failed.Retry();

        Assert.IsTrue(response.Success, "Expected the repeated navigation to succeed.");
        Assert.Contains(request => request.Request.NameSegment.Name == neverLoaded, host.Plan.Navigated, "Expected the page that was not loaded to be shown again.");
        Assert.AreEqual("Building/b1/Details/Floors", host.Root.ActualRoute.ToPath(), "Expected the whole route to be shown.");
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
    public async Task A_view_that_is_not_loaded_in_time_again_must_put_back_the_entity_from_before_the_first_navigation()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer(), services => services.AddInheritedScopedInstance<Building>());
        // The region takes the view that was not loaded out
        host.Plan.CanClear = _ => true;
        var provider = host.RootScope.ServiceProvider;
        var shown = new Building("b1", "Hall");
        provider.SetScopedInstance(shown);
        var load = new TaskCompletionSource();
        var creation = new TaskCompletionSource();
        bool IsRepeat(NavigationRequest request)
         => request.NameSegment.Name == TestRoutes.Building
            && host.Plan.Navigated.Count(navigated => navigated.Request.NameSegment.Name == TestRoutes.Building) == 2;
        host.Plan.Loading = segment => segment.Name == TestRoutes.Building ? load.Task : null;
        host.Plan.Hold = (_, request) => IsRepeat(request) ? creation.Task : null;
        host.Plan.Intercept = (_, request) => IsRepeat(request) ? new NavigationResult(request, isSkipped: true) : null;
        var first = host.Root.NavigateRouteAsync(this, "Building/b2/Menu").AsTask();
        var repeated = host.Root.NavigateRouteAsync(this, "Building/b2/Menu").AsTask();

        load.SetException(new TimeoutException("The view of 'Building' was not loaded."));
        await first;
        creation.SetResult();
        await repeated;

        Assert.AreSame(shown, provider.GetInstance<Building>(), "Expected the page that was shown before both navigations to get its building back.");
    }

    [TestMethod]
    public async Task Two_pages_whose_views_are_not_loaded_in_time_must_put_back_the_entity_from_before_the_first_navigation()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer(), services => services.AddInheritedScopedInstance<Building>());
        // The region takes the view that was not loaded out
        host.Plan.CanClear = _ => true;
        var provider = host.RootScope.ServiceProvider;
        var shown = new Building("b1", "Hall");
        provider.SetScopedInstance(shown);
        var load = new TaskCompletionSource();
        var creation = new TaskCompletionSource();
        bool IsNewer(NavigationRequest request)
         => request.NameSegment.Name == TestRoutes.Building
            && host.Plan.Navigated.Count(navigated => navigated.Request.NameSegment.Name == TestRoutes.Building) == 2;
        host.Plan.Loading = segment => segment.Name == TestRoutes.Building ? load.Task : null;
        host.Plan.Hold = (_, request) => IsNewer(request) ? creation.Task : null;
        var older = host.Root.NavigateRouteAsync(this, "Building/b2/Menu", NavigationData.Empty.SetItem(TestRoutes.BuildingData, new Building("b2", "Annex"))).AsTask();
        var newer = host.Root.NavigateRouteAsync(this, "Building/b3/Menu").AsTask();

        load.SetException(new TimeoutException("The view of 'Building' was not loaded."));
        await older;
        creation.SetResult();
        await newer;

        Assert.AreSame(shown, provider.GetInstance<Building>(), "Expected the page that was shown before both navigations to get its building back.");
    }

    [TestMethod]
    public async Task A_page_that_replaces_a_page_whose_view_is_not_loaded_yet_must_put_back_the_entity_from_before_both_when_neither_view_is_loaded_in_time()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer(), services => services.AddInheritedScopedInstance<Building>());
        // The region takes the view that was not loaded out
        host.Plan.CanClear = _ => true;
        var provider = host.RootScope.ServiceProvider;
        var shown = new Building("b1", "Hall");
        provider.SetScopedInstance(shown);
        var olderLoad = new TaskCompletionSource();
        var newerLoad = new TaskCompletionSource();
        var loads = new Queue<Task>([olderLoad.Task, newerLoad.Task]);
        host.Plan.Loading = segment => segment.Name == TestRoutes.Building && loads.TryDequeue(out var load) ? load : null;
        var older = host.Root.NavigateRouteAsync(this, "Building/b2/Menu", NavigationData.Empty.SetItem(TestRoutes.BuildingData, new Building("b2", "Annex"))).AsTask();
        var newer = host.Root.NavigateRouteAsync(this, "Building/b3/Menu", NavigationData.Empty.SetItem(TestRoutes.BuildingData, new Building("b3", "Cellar"))).AsTask();

        olderLoad.SetException(new TimeoutException("The view of 'Building' was not loaded."));
        await older;
        newerLoad.SetException(new TimeoutException("The view of 'Building' was not loaded."));
        await newer;

        Assert.AreSame(shown, provider.GetInstance<Building>(), "Expected the page that was shown before both navigations to get its building back.");
    }

    [TestMethod]
    public async Task A_page_whose_view_is_not_loaded_in_time_must_put_back_the_entity_from_before_an_older_navigation_that_failed_while_its_view_was_created()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer(), services => services.AddInheritedScopedInstance<Building>());
        // The region takes the view that was not loaded out
        host.Plan.CanClear = _ => true;
        var provider = host.RootScope.ServiceProvider;
        var shown = new Building("b1", "Hall");
        provider.SetScopedInstance(shown);
        var olderCreation = new TaskCompletionSource();
        var newerCreation = new TaskCompletionSource();
        var creations = new Queue<Task>([olderCreation.Task, newerCreation.Task]);
        host.Plan.Hold = (_, request) => request.NameSegment.Name == TestRoutes.Building && creations.TryDequeue(out var creation) ? creation : null;
        host.Plan.NeverLoads = segment => segment.Name == TestRoutes.Building;
        var older = host.Root.NavigateRouteAsync(this, "Building/b2/Menu", NavigationData.Empty.SetItem(TestRoutes.BuildingData, new Building("b2", "Annex"))).AsTask();
        var newer = host.Root.NavigateRouteAsync(this, "Building/b3/Menu", NavigationData.Empty.SetItem(TestRoutes.BuildingData, new Building("b3", "Cellar"))).AsTask();

        olderCreation.SetException(new InvalidOperationException("The view of 'Building' was not created."));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => older);
        newerCreation.SetResult();
        await newer;

        Assert.AreSame(shown, provider.GetInstance<Building>(), "Expected the page that was shown before both navigations to get its building back.");
    }

    [TestMethod]
    public async Task A_page_whose_view_is_not_loaded_in_time_must_put_back_the_entity_from_before_an_older_navigation_that_failed_after_the_page_was_shown()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer(), services => services.AddInheritedScopedInstance<Building>());
        // The region takes the view that was not loaded out
        host.Plan.CanClear = _ => true;
        var provider = host.RootScope.ServiceProvider;
        var shown = new Building("b1", "Hall");
        provider.SetScopedInstance(shown);
        var olderCreation = new TaskCompletionSource();
        var newerLoad = new TaskCompletionSource();
        var creations = new Queue<Task>([olderCreation.Task]);
        host.Plan.Hold = (_, request) => request.NameSegment.Name == TestRoutes.Building && creations.TryDequeue(out var creation) ? creation : null;
        host.Plan.Loading = segment => segment.Name == TestRoutes.Building ? newerLoad.Task : null;
        var older = host.Root.NavigateRouteAsync(this, "Building/b2/Menu", NavigationData.Empty.SetItem(TestRoutes.BuildingData, new Building("b2", "Annex"))).AsTask();
        var newer = host.Root.NavigateRouteAsync(this, "Building/b3/Menu", NavigationData.Empty.SetItem(TestRoutes.BuildingData, new Building("b3", "Cellar"))).AsTask();

        olderCreation.SetException(new InvalidOperationException("The view of 'Building' was not created."));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => older);
        newerLoad.SetException(new TimeoutException("The view of 'Building' was not loaded."));
        await newer;

        Assert.AreSame(shown, provider.GetInstance<Building>(), "Expected the page that was shown before both navigations to get its building back.");
    }

    [TestMethod]
    public async Task A_page_whose_view_is_not_loaded_in_time_must_not_put_back_the_entity_from_before_a_page_whose_view_loaded_before_it()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer(), services => services.AddInheritedScopedInstance<Building>());
        // The region takes the view that was not loaded out
        host.Plan.CanClear = _ => true;
        var provider = host.RootScope.ServiceProvider;
        provider.SetScopedInstance(new Building("b1", "Hall"));
        var olderLoad = new TaskCompletionSource();
        var newerLoad = new TaskCompletionSource();
        var loads = new Queue<Task>([olderLoad.Task, newerLoad.Task, Task.FromException(new TimeoutException("The view of 'Building' was not loaded."))]);
        host.Plan.Loading = segment => segment.Name == TestRoutes.Building && loads.TryDequeue(out var load) ? load : null;
        var cellar = new Building("b3", "Cellar");
        var older = host.Root.NavigateRouteAsync(this, "Building/b2/Menu", NavigationData.Empty.SetItem(TestRoutes.BuildingData, new Building("b2", "Annex"))).AsTask();
        var newer = host.Root.NavigateRouteAsync(this, "Building/b3/Menu", NavigationData.Empty.SetItem(TestRoutes.BuildingData, cellar)).AsTask();
        olderLoad.SetException(new TimeoutException("The view of 'Building' was not loaded."));
        await older;
        newerLoad.SetResult();
        await newer;

        await host.Root.NavigateRouteAsync(this, "Building/b4/Menu", NavigationData.Empty.SetItem(TestRoutes.BuildingData, new Building("b4", "Roof")));

        Assert.AreSame(cellar, provider.GetInstance<Building>(), "Expected the page whose view had loaded to get its building back.");
    }

    [TestMethod]
    public async Task Three_pages_whose_views_are_not_loaded_in_time_one_after_the_other_must_put_back_the_entity_from_before_the_first_navigation()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer(), services => services.AddInheritedScopedInstance<Building>());
        // The region takes the view that was not loaded out
        host.Plan.CanClear = _ => true;
        var provider = host.RootScope.ServiceProvider;
        var shown = new Building("b1", "Hall");
        provider.SetScopedInstance(shown);
        var firstLoad = new TaskCompletionSource();
        var secondLoad = new TaskCompletionSource();
        var thirdLoad = new TaskCompletionSource();
        var creation = new TaskCompletionSource();
        var loads = new Queue<Task>([firstLoad.Task, secondLoad.Task, thirdLoad.Task]);
        bool IsSecond(NavigationRequest request)
         => request.NameSegment.Name == TestRoutes.Building
            && host.Plan.Navigated.Count(navigated => navigated.Request.NameSegment.Name == TestRoutes.Building) == 2;
        host.Plan.Loading = segment => segment.Name == TestRoutes.Building && loads.TryDequeue(out var load) ? load : null;
        host.Plan.Hold = (_, request) => IsSecond(request) ? creation.Task : null;
        var first = host.Root.NavigateRouteAsync(this, "Building/b2/Menu", NavigationData.Empty.SetItem(TestRoutes.BuildingData, new Building("b2", "Annex"))).AsTask();
        var second = host.Root.NavigateRouteAsync(this, "Building/b3/Menu", NavigationData.Empty.SetItem(TestRoutes.BuildingData, new Building("b3", "Cellar"))).AsTask();
        firstLoad.SetException(new TimeoutException("The view of 'Building' was not loaded."));
        await first;
        creation.SetResult();
        var third = host.Root.NavigateRouteAsync(this, "Building/b4/Menu", NavigationData.Empty.SetItem(TestRoutes.BuildingData, new Building("b4", "Roof"))).AsTask();

        secondLoad.SetException(new TimeoutException("The view of 'Building' was not loaded."));
        await second;
        thirdLoad.SetException(new TimeoutException("The view of 'Building' was not loaded."));
        await third;

        Assert.AreSame(shown, provider.GetInstance<Building>(), "Expected the page that was shown before the three navigations to get its building back.");
    }

    [TestMethod]
    public async Task A_skipped_repeat_whose_view_is_not_loaded_in_time_after_the_page_was_removed_must_not_put_back_its_entity()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer(), services => services.AddInheritedScopedInstance<Building>());
        host.Plan.CanClear = _ => true;
        var provider = host.RootScope.ServiceProvider;
        var shown = new Building("b1", "Hall");
        provider.SetScopedInstance(shown);
        var load = new TaskCompletionSource();
        bool IsRepeat(NavigationRequest request)
         => request.NameSegment.Name == TestRoutes.Building
            && host.Plan.Navigated.Count(navigated => navigated.Request.NameSegment.Name == TestRoutes.Building) == 2;
        host.Plan.Loading = segment => segment.Name == TestRoutes.Building ? load.Task : null;
        host.Plan.Intercept = (_, request) => IsRepeat(request) ? new NavigationResult(request, isSkipped: true) : null;
        var first = host.Root.NavigateRouteAsync(this, "Building/b2/Menu", NavigationData.Empty.SetItem(TestRoutes.BuildingData, new Building("b2", "Annex"))).AsTask();
        var repeated = host.Root.NavigateRouteAsync(this, "Building/b2/Menu").AsTask();

        load.SetException(new TimeoutException("The view of 'Building' was not loaded."));
        var firstResponse = await first;
        var repeatedResponse = await repeated;

        // The page was taken back, not replaced, so both navigations that waited for its view have failed
        Assert.IsInstanceOfType<NavigationFailedResponse>(firstResponse, "Expected the view that was not loaded to fail its navigation.");
        Assert.IsInstanceOfType<NavigationFailedResponse>(repeatedResponse, "Expected it to fail the repeat that waited for it too.");
        Assert.AreSame(shown, provider.GetInstance<Building>(), "Expected the page that was shown before both navigations to keep its building.");
        Assert.AreEqual(1, ((FakeNavigator)host.Root).ClearCount, "Expected the page to be removed once.");
    }

    [TestMethod]
    [DataRow(false, "Building/b1/Menu", DisplayName = "another page was shown")]
    [DataRow(true, "", DisplayName = "the region was emptied")]
    public async Task A_skipped_repeat_whose_view_is_not_loaded_in_time_after_the_region_has_moved_on_from_the_removal_must_be_given_up(
        bool isEmptied,
        string shown
    )
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        host.Plan.CanClear = _ => true;
        var firstLoad = new TaskCompletionSource();
        var repeatedLoad = new TaskCompletionSource();
        var loads = new Queue<Task>([firstLoad.Task, repeatedLoad.Task]);
        bool IsRepeat(NavigationRequest request)
         => request.NameSegment.Name == TestRoutes.Login
            && host.Plan.Navigated.Count(navigated => navigated.Request.NameSegment.Name == TestRoutes.Login) == 2;
        host.Plan.Loading = segment => segment.Name == TestRoutes.Login && loads.TryDequeue(out var load) ? load : null;
        host.Plan.Intercept = (_, request) => IsRepeat(request) ? new NavigationResult(request, isSkipped: true) : null;
        var first = host.Root.NavigateRouteAsync(this, "Login").AsTask();
        var repeated = host.Root.NavigateRouteAsync(this, "Login").AsTask();
        firstLoad.SetException(new TimeoutException("The view of 'Login' was not loaded."));
        await first;
        if (isEmptied) host.Root.TryClear();
        else await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var failures = new List<NavigationFailedResponse>();
        host.Status.NavigationFailed += (_, failed) => failures.Add(failed);

        repeatedLoad.SetException(new TimeoutException("The view of 'Login' was not loaded."));
        var response = await repeated;

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected nobody to wait for the page of the repeat any more.");
        Assert.IsEmpty(failures, "Expected no error about a page that was left.");
        Assert.AreEqual(shown, host.Root.ActualRoute.ToPath(), "Expected what the region has moved on to.");
    }

    [TestMethod]
    public async Task A_page_whose_view_a_skipped_repeat_finds_loaded_must_not_be_removed_when_a_later_navigation_fails()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        host.Plan.CanClear = _ => true;
        var load = new TaskCompletionSource();
        var creation = new TaskCompletionSource();
        bool IsRepeat(NavigationRequest request)
         => request.NameSegment.Name == TestRoutes.Login
            && host.Plan.Navigated.Count(navigated => navigated.Request.NameSegment.Name == TestRoutes.Login) == 2;
        host.Plan.Loading = segment => segment.Name == TestRoutes.Login ? load.Task : null;
        host.Plan.Hold = (_, request) => IsRepeat(request) ? creation.Task : null;
        host.Plan.Intercept = (_, request) => IsRepeat(request) ? new NavigationResult(request, isSkipped: true) : null;
        var first = host.Root.NavigateRouteAsync(this, "Login").AsTask();
        var repeated = host.Root.NavigateRouteAsync(this, "Login").AsTask();
        load.SetException(new TimeoutException("The view of 'Login' was not loaded."));
        await first;
        host.Plan.Loading = null;
        creation.SetResult();
        Assert.IsTrue((await repeated).Success, "Expected the repeat to find the view loaded.");
        host.Plan.Intercept = (_, request) => request.NameSegment.Name == TestRoutes.Building ? new NavigationResult("No building") : null;

        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");

        Assert.AreEqual("Login", host.Root.ActualRoute.ToPath(), "Expected the page whose view has loaded to stay.");
        Assert.AreEqual(0, ((FakeNavigator)host.Root).ClearCount, "Expected the region not to be emptied.");
    }

    [TestMethod]
    public async Task A_page_that_a_view_not_loaded_in_time_replaced_must_stay_recorded_as_when_the_two_do_not_overlap()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        host.Plan.CanClear = _ => true;
        var load = new TaskCompletionSource();
        var creation = new TaskCompletionSource();
        host.Plan.Loading = segment => segment.Name == TestRoutes.Building ? load.Task : null;
        host.Plan.Hold = (_, request) => request.NameSegment.Name == TestRoutes.Building ? creation.Task : null;
        var replacing = host.Root.NavigateRouteAsync(this, "Building/b1/Menu").AsTask();
        await host.Root.NavigateRouteAsync(this, "Login");

        creation.SetResult();
        load.SetException(new TimeoutException("The view of 'Building' was not loaded."));
        await replacing;

        Assert.AreEqual(string.Empty, host.Root.ActualRoute.ToPath(), "Expected the region to be emptied.");
        Assert.AreSequenceEqual(new[] { "Login" }, host.Root.Journal.Entries.Select(entry => entry.Path), "Expected the history that the page and the failed navigation give one after the other.");
    }

    [TestMethod]
    [DataRow(true, DisplayName = "The view of the older page has loaded")]
    [DataRow(false, DisplayName = "The view of the older page is still loading")]
    public async Task A_view_that_is_not_loaded_in_time_must_not_remove_the_page_of_an_older_navigation_that_was_shown_after_it(bool olderLoadsFirst)
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        host.Plan.CanClear = _ => true;
        var olderLoad = new TaskCompletionSource();
        var newerLoad = new TaskCompletionSource();
        var creation = new TaskCompletionSource();
        host.Plan.Loading = segment => segment.Name == TestRoutes.Building ? newerLoad.Task : olderLoad.Task;
        host.Plan.Hold = (_, request) => request.NameSegment.Name == TestRoutes.Login ? creation.Task : null;
        var older = host.Root.NavigateRouteAsync(this, "Login").AsTask();
        var newer = host.Root.NavigateRouteAsync(this, "Building/b1/Menu").AsTask();
        creation.SetResult();
        if (olderLoadsFirst) olderLoad.SetResult();

        newerLoad.SetException(new TimeoutException("The view of 'Building' was not loaded."));
        await newer;
        olderLoad.TrySetResult();
        await older;

        Assert.AreEqual("Login", host.Root.ActualRoute.ToPath(), "Expected the page whose view was created last to stay.");
        Assert.AreEqual(0, ((FakeNavigator)host.Root).ClearCount, "Expected the region not to be emptied.");
    }

    [TestMethod]
    public async Task A_page_of_an_older_navigation_that_is_shown_while_the_removal_of_a_newer_page_waits_must_not_be_removed()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        host.Plan.CanClear = _ => true;
        var olderLoad = new TaskCompletionSource();
        var newerLoad = new TaskCompletionSource();
        var olderCreation = new TaskCompletionSource();
        var newestCreation = new TaskCompletionSource();
        bool IsNewest(NavigationRequest request)
         => request.NameSegment.Name == TestRoutes.Building
            && host.Plan.Navigated.Count(navigated => navigated.Request.NameSegment.Name == TestRoutes.Building) == 2;
        host.Plan.Loading = segment => segment.Name == TestRoutes.Building ? newerLoad.Task : olderLoad.Task;
        host.Plan.Hold = (_, request) => request.NameSegment.Name == TestRoutes.Login ? olderCreation.Task : IsNewest(request) ? newestCreation.Task : null;
        host.Plan.Intercept = (_, request) => IsNewest(request) ? new NavigationResult("No building") : null;
        var older = host.Root.NavigateRouteAsync(this, "Login").AsTask();
        var newer = host.Root.NavigateRouteAsync(this, "Building/b1/Menu").AsTask();
        var newest = host.Root.NavigateRouteAsync(this, "Building/b2/Menu").AsTask();
        newerLoad.SetException(new TimeoutException("The view of 'Building' was not loaded."));
        await newer;
        olderCreation.SetResult();

        newestCreation.SetResult();
        await newest;
        olderLoad.SetResult();
        await older;

        Assert.AreEqual("Login", host.Root.ActualRoute.ToPath(), "Expected the page whose view was created last to stay.");
        Assert.AreEqual(0, ((FakeNavigator)host.Root).ClearCount, "Expected the region not to be emptied.");
    }

    [TestMethod]
    public async Task A_failed_navigation_must_not_give_back_the_region_of_a_page_that_an_older_navigation_replaced_meanwhile()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        var olderCreation = new TaskCompletionSource();
        var newestCreation = new TaskCompletionSource();
        bool IsNewest(NavigationRequest request)
         => request.NameSegment.Name == TestRoutes.Building
            && host.Plan.Navigated.Count(navigated => navigated.Request.NameSegment.Name == TestRoutes.Building) == 2;
        host.Plan.Hold = (_, request) => request.NameSegment.Name == TestRoutes.Login ? olderCreation.Task : IsNewest(request) ? newestCreation.Task : null;
        host.Plan.Intercept = (_, request) => IsNewest(request) ? new NavigationResult("No building") : null;
        var older = host.Root.NavigateRouteAsync(this, "Login").AsTask();
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var newest = host.Root.NavigateRouteAsync(this, "Building/b2/Menu").AsTask();
        olderCreation.SetResult();
        await older;

        newestCreation.SetResult();
        await newest;

        Assert.AreEqual("Login", host.Root.ActualRoute.ToPath(), "Expected the region of the replaced page not to come back.");
    }

    [TestMethod]
    public async Task A_page_of_an_older_navigation_that_was_shown_later_and_is_not_loaded_in_time_must_put_back_the_entity_from_before_both()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer(), services => services.AddInheritedScopedInstance<Building>());
        host.Plan.CanClear = _ => true;
        var provider = host.RootScope.ServiceProvider;
        var shown = new Building("b1", "Hall");
        provider.SetScopedInstance(shown);
        var firstLoad = new TaskCompletionSource();
        var secondLoad = new TaskCompletionSource();
        var loads = new Queue<Task>([firstLoad.Task, secondLoad.Task]);
        var creation = new TaskCompletionSource();
        var creations = new Queue<Task>([creation.Task]);
        host.Plan.Loading = segment => segment.Name == TestRoutes.Building && loads.TryDequeue(out var load) ? load : null;
        host.Plan.Hold = (_, request) => request.NameSegment.Name == TestRoutes.Building && creations.TryDequeue(out var held) ? held : null;
        var older = host.Root.NavigateRouteAsync(this, "Building/b2/Menu", NavigationData.Empty.SetItem(TestRoutes.BuildingData, new Building("b2", "Annex"))).AsTask();
        var newer = host.Root.NavigateRouteAsync(this, "Building/b3/Menu", NavigationData.Empty.SetItem(TestRoutes.BuildingData, new Building("b3", "Cellar"))).AsTask();
        creation.SetResult();

        firstLoad.SetException(new TimeoutException("The view of 'Building' was not loaded."));
        await newer;
        secondLoad.SetException(new TimeoutException("The view of 'Building' was not loaded."));
        await older;

        Assert.AreSame(shown, provider.GetInstance<Building>(), "Expected the page that was shown before both navigations to get its building back.");
        Assert.AreEqual(1, ((FakeNavigator)host.Root).ClearCount, "Expected the page of the older navigation to be removed once.");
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
