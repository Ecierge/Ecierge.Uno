namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Navigators;
using Ecierge.Uno.Navigation.Tests.Doubles;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

/// <summary>
/// A selector shows and hides the pages of its items. A page attaches the region inside it once, when it is laid out
/// for the first time, which can be after the navigation has selected its item.
/// </summary>
[TestClass, UnitTestCategory, NavigationTestCategory]
public class SelectorRegionTests
{
    public TestContext TestContext { get; set; } = null!;

    private static readonly TimeSpan RegionTimeout = TimeSpan.FromSeconds(3);

    private static string[] Paths(NavigationTestHost host) => host.Root.Journal.Entries.Select(e => e.Path).ToArray();

    private static FakeSelectorNavigator SelectorOf(NavigationTestHost host) => (FakeSelectorNavigator)host.Root.ChildNavigator!;

    /// <summary>Gets the names of the dialogs that are on the screen, also those that are not in the route.</summary>
    private static string[] OpenDialogs(NavigationTestHost host)
     => host.Plan.Alive.OfType<FakeDialogNavigator>().Where(dialog => dialog.IsOpen).Select(dialog => dialog.Region.Segment.Name).ToArray();

    /// <summary>
    /// Creates a host with the page Form, whose selector has the items Mechanical, Physical, Digital and Report and the
    /// dialog Note. The pages of Physical and Digital have a selector of their own, and Physical has the dialog Edit.
    /// The page of Report is for the report of a value, with the page Details below it.
    /// </summary>
    private static NavigationTestHost CreateHost(
        FakeTimeProvider? time = null,
        IAuthorizationService? rules = null,
        bool isReportValueOptional = false,
        bool hasNoteOptionalValue = false
    )
    {
        var host = NavigationTestHost.Create(
            (views, _, routes) =>
            {
                views.Register(new ViewMap<PageView>());
                routes.Register((v, _) => [
                    new NameSegment("Login", v[typeof(PageView)], nested: [new DialogSegment("Help", v[typeof(PageView)])]),
                    new NameSegment("Form", v[typeof(PageView)], nested: [
                        new NameSegment("Mechanical", isDefault: true),
                        new NameSegment("Physical", nested: [
                            new NameSegment("Owned", isDefault: true),
                            new NameSegment("Leased", nested: [new NameSegment("Contract")]),
                            new NameSegment("Rented", nested: [new NameSegment("Terms", isDefault: true)]),
                            new DialogSegment("Edit", v[typeof(PageView)])
                        ]),
                        new NameSegment("Digital", nested: [new NameSegment("Domain", isDefault: true), new NameSegment("Website")]),
                        new NameSegment("Report", v[typeof(PageView)], new DataSegment("ReportId", null, !isReportValueOptional, new NameSegment("Details", v[typeof(PageView)]))),
                        hasNoteOptionalValue
                            ? new DialogSegment("Note", v[typeof(PageView)], new DataSegment("NoteId", null, false))
                            : new DialogSegment("Note", v[typeof(PageView)])
                    ])
                ]);
            },
            services =>
            {
                services.AddSingleton<TimeProvider>(time ?? new FakeTimeProvider());
                if (rules is not null) services.RemoveAll<IAuthorizationService>().AddSingleton(rules);
            },
            options => options with { RegionTimeout = RegionTimeout }
        );
        // A page with nothing but dialogs has no region
        host.Plan.ChildNavigatorType = segment => segment.Nested.Any(nested => nested is not DialogSegment) ? typeof(FakeSelectorNavigator) : null;
        return host;
    }

    /// <summary>
    /// Selects the item of a page with a route of one segment, which names nothing below the page.
    /// </summary>
    private static ValueTask<NavigationResponse> SelectAsync(FakeSelectorNavigator selector, string name)
     => selector.NavigateRouteAsync(selector, Routing.Route.Empty.Add(selector.Region.Segment.Nested.Single(s => s.Name == name)));

    [TestMethod]
    public async Task A_page_that_attaches_its_region_late_must_show_the_rest_of_the_route()
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = segment => segment.Name == "Physical";

        var pending = host.Root.NavigateRouteAsync(this, "Form/Physical/Leased").AsTask();
        var isWaiting = !pending.IsCompleted;
        SelectorOf(host).AttachRegion("Physical");
        var response = await pending;

        Assert.IsTrue(isWaiting, "Expected the navigation to wait for the region.");
        Assert.IsTrue(response.Success, "Expected the rest of the route to be shown in the region.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.ActualRoute.ToPath(), "Expected the whole route to be shown.");
        Assert.AreSequenceEqual(new[] { "Form/Physical/Leased" }, Paths(host), "Expected the whole route to be recorded.");
    }

    [TestMethod]
    public async Task A_page_whose_item_is_selected_must_get_its_default_pages_when_it_attaches_its_region_late()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Mechanical");
        host.Plan.AttachesLate = segment => segment.Name == "Physical";

        var pending = SelectorOf(host).SelectByUserAsync("Physical").AsTask();
        var isWaiting = !pending.IsCompleted;
        SelectorOf(host).AttachRegion("Physical");
        var response = await pending;

        Assert.IsTrue(isWaiting, "Expected the selection to wait for the region.");
        Assert.IsTrue(response.Success, "Expected the item to be selected.");
        Assert.AreEqual("Form/Physical/Owned", host.Root.ActualRoute.ToPath(), "Expected the default page in the region.");
    }

    [TestMethod]
    [DataRow("Form/Mechanical", "Digital/Website", "Form/Digital/Website", DisplayName = "to another item")]
    [DataRow("Form/Mechanical", "Physical/Leased", "Form/Physical/Leased", DisplayName = "to a page of the same item")]
    [DataRow("Form/Physical/Rented/Terms", "Physical/Leased", "Form/Physical/Leased", DisplayName = "to a page of the same item, which was shown before")]
    public async Task A_navigation_that_the_handler_of_a_selection_starts_must_replace_the_one_that_selects_the_item(string before, string newer, string shown)
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, before);
        var selector = SelectorOf(host);
        await selector.SelectByUserAsync("Mechanical");
        Task<NavigationResponse>? redirecting = null;
        selector.Selecting = item =>
        {
            if (item.Name == "Physical") redirecting ??= selector.NavigateRouteAsync(this, newer).AsTask();
        };

        var selecting = selector.NavigateRouteAsync(this, "Physical").AsTask();
        var response = await selecting.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);
        var redirected = await redirecting!.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsTrue(redirected.Success, "Expected the page that the handler went to.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation that selected the item to be given up.");
        Assert.AreEqual(shown, host.Root.ActualRoute.ToPath(), "Expected the route of the page that the handler went to.");
        Assert.AreEqual(selector.Route.LastNamedSegment!.NameSegment.Name, selector.Selected, "Expected the item of the route to be the one that is selected.");
        Assert.AreEqual(shown, host.Root.Journal.Current!.Path, "Expected the history to have that page.");
    }

    [TestMethod]
    public async Task A_selected_item_whose_page_never_attaches_a_region_must_fail_the_selection_after_the_time()
    {
        var time = new FakeTimeProvider();
        using var host = CreateHost(time);
        host.Plan.AttachesLate = segment => segment.Name == "Physical";
        await host.Root.NavigateRouteAsync(this, "Form");
        var failures = new List<NavigationFailedResponse>();
        host.Status.NavigationFailed += (_, failed) => failures.Add(failed);

        var pending = SelectorOf(host).SelectByUserAsync("Physical").AsTask();
        time.Advance(RegionTimeout);
        var response = await pending;

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the selection to fail.");
        Assert.AreSequenceEqual(new[] { "The page 'Form/Physical' has no region to show 'Owned'" }, failed.Errors, "Expected the reason.");
        Assert.AreEqual("Form/Physical/Owned", failed.RequestedRoute!.ToPath(), "Expected the item with its default page to be kept for the retry.");
        Assert.HasCount(1, failures, "Expected the failure to be announced.");
        Assert.AreEqual("Form/Physical", host.Root.ActualRoute.ToPath(), "Expected the page without a region to stay.");
    }

    [TestMethod]
    [DataRow("Form/Mechanical", DisplayName = "by the selector")]
    [DataRow("Login", DisplayName = "by the region around it")]
    public async Task A_selected_item_whose_page_is_replaced_while_its_region_is_waited_for_must_give_the_selection_up(string newer)
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = segment => segment.Name == "Physical";
        await host.Root.NavigateRouteAsync(this, "Form");
        var failures = new List<NavigationFailedResponse>();
        host.Status.NavigationFailed += (_, failed) => failures.Add(failed);
        var pending = SelectorOf(host).SelectByUserAsync("Physical").AsTask();

        var shown = await host.Root.NavigateToAsync(this, host.Root.ParseRoute(newer));
        var response = await pending;

        Assert.IsTrue(shown.Success, "Expected the newer page to be shown.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected nobody to wait for the region of a page that was left.");
        Assert.IsEmpty(failures, "Expected no error about a page that the user left.");
        Assert.AreEqual(newer, host.Root.ActualRoute.ToPath(), "Expected the newer page to stay.");
        Assert.AreEqual(newer, host.Root.Journal.Current!.Path, "Expected the newer page to be recorded.");
    }

    [TestMethod]
    public async Task Going_back_while_the_region_of_a_selected_item_is_waited_for_must_give_the_selection_up()
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = segment => segment.Name == "Physical";
        await host.Root.NavigateRouteAsync(this, "Login");
        await host.Root.NavigateRouteAsync(this, "Form");
        var pending = SelectorOf(host).SelectByUserAsync("Physical").AsTask();

        var back = await host.Root.GoBackAsync(this);
        var response = await pending;

        Assert.IsTrue(back.Success, "Expected the move to show its page.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the selection that waited to be given up.");
        Assert.AreEqual("Login", host.Root.ActualRoute.ToPath(), "Expected the page of the move.");
    }

    [TestMethod]
    public async Task A_page_that_never_attaches_a_region_must_fail_the_navigation_after_the_time()
    {
        var time = new FakeTimeProvider();
        using var host = CreateHost(time);
        host.Plan.AttachesLate = _ => true;

        var pending = host.Root.NavigateRouteAsync(this, "Form/Physical/Leased").AsTask();
        time.Advance(RegionTimeout - TimeSpan.FromSeconds(1));
        var isWaiting = !pending.IsCompleted;
        time.Advance(TimeSpan.FromSeconds(1));
        var response = await pending;

        Assert.IsTrue(isWaiting, "Expected the navigation to wait for the time of the options.");
        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the navigation to fail.");
        Assert.AreSequenceEqual(new[] { "The page 'Form/Physical' has no region to show 'Leased'" }, failed.Errors, "Expected the reason.");
        Assert.AreEqual("Form/Physical", host.Root.ActualRoute.ToPath(), "Expected the page without a region to stay.");
    }

    [TestMethod]
    public async Task Going_back_to_a_page_that_the_selector_shows_again_must_show_the_rest_of_the_route()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Physical/Leased");
        var region = SelectorOf(host).ChildNavigator;
        await SelectorOf(host).NavigateRouteAsync(this, "Digital/Website");

        var response = await host.Root.GoBackAsync(this);

        Assert.IsTrue(response.Success, "Expected the region that the page attached before to be used again.");
        Assert.AreSame(region, SelectorOf(host).ChildNavigator, "Expected the region of the page.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.ActualRoute.ToPath(), "Expected the whole route to be shown.");
    }

    [TestMethod]
    public async Task A_page_that_the_user_selects_again_must_keep_what_is_shown_below_it()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Physical/Leased");
        await SelectorOf(host).NavigateRouteAsync(this, "Digital/Website");

        var response = await SelectorOf(host).SelectByUserAsync("Physical");

        Assert.IsTrue(response.Success, "Expected the page to be shown.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.ActualRoute.ToPath(), "Expected the route to have what the region of the page shows.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.Journal.Current!.Path, "Expected the history to have it too.");
    }

    [TestMethod]
    public async Task A_region_of_a_page_that_is_hidden_must_not_replace_the_region_that_is_shown()
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = segment => segment.Name == "Digital";
        await host.Root.NavigateRouteAsync(this, "Form/Physical/Leased");

        var hidden = SelectorOf(host).AttachRegion("Digital");
        var routeAfterAttach = host.Root.ActualRoute.ToPath();
        var response = await SelectorOf(host).NavigateRouteAsync(this, "Digital/Website");

        Assert.AreEqual("Form/Physical/Leased", routeAfterAttach, "Expected the page that is shown to stay the one of the route.");
        Assert.IsTrue(response.Success, "Expected the region to be found when its page is shown.");
        Assert.AreSame(hidden, SelectorOf(host).ChildNavigator, "Expected the region that was attached while the page was hidden.");
        Assert.AreEqual("Form/Digital/Website", host.Root.ActualRoute.ToPath(), "Expected the whole route to be shown.");
    }

    [TestMethod]
    public async Task A_region_that_is_attached_while_its_item_is_selected_must_get_the_route_of_its_page()
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = _ => true;
        await host.Root.NavigateRouteAsync(this, "Form");
        var selector = SelectorOf(host);
        selector.Selecting = segment => selector.AttachRegion(segment.Name);

        var response = await SelectAsync(selector, "Physical");

        Assert.IsTrue(response.Success, "Expected the page to be shown.");
        Assert.IsNotNull(selector.ChildNavigator, "Expected the region to be the one of the page.");
        Assert.AreEqual("Form/Physical", host.Root.ActualRoute.ToPath(), "Expected the route of the page.");
    }

    [TestMethod]
    public async Task A_region_that_the_page_before_attaches_while_another_item_is_selected_must_not_be_the_one_of_the_new_page()
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = _ => true;
        await host.Root.NavigateRouteAsync(this, "Form");
        var selector = SelectorOf(host);
        await SelectAsync(selector, "Physical");
        selector.Selecting = _ => selector.AttachRegion("Physical");

        await SelectAsync(selector, "Mechanical");

        Assert.IsNull(selector.ChildNavigator, "Expected the new page to have no region.");
        Assert.AreEqual("Form/Mechanical", host.Root.ActualRoute.ToPath(), "Expected the route of the new page.");
    }

    [TestMethod]
    public async Task A_region_that_was_detached_must_not_be_used_again()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Physical/Leased");
        var detached = SelectorOf(host).ChildNavigator;
        await SelectorOf(host).NavigateRouteAsync(this, "Digital/Website");
        SelectorOf(host).DetachRegion("Physical");
        host.Plan.AttachesLate = _ => true;

        var pending = host.Root.GoBackAsync(this).AsTask();
        var isWaiting = !pending.IsCompleted;
        SelectorOf(host).AttachRegion("Physical");
        var response = await pending;

        Assert.IsTrue(isWaiting, "Expected the page to have no region until it attaches a new one.");
        Assert.IsTrue(response.Success, "Expected the rest of the route to be shown in the new region.");
        Assert.AreNotSame(detached, SelectorOf(host).ChildNavigator, "Expected the region that the page attached anew.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.ActualRoute.ToPath(), "Expected the whole route to be shown.");
    }

    [TestMethod]
    public async Task Going_back_while_a_region_is_waited_for_must_give_the_navigation_up()
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = _ => true;
        await host.Root.NavigateRouteAsync(this, "Login");
        await host.Root.NavigateRouteAsync(this, "Form");
        var pending = host.Root.NavigateRouteAsync(this, "Form/Physical/Leased").AsTask();

        var back = await host.Root.GoBackAsync(this);
        var response = await pending;

        Assert.IsTrue(back.Success, "Expected the move to show its page.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation that waited to be given up.");
        Assert.AreEqual("Login", host.Root.ActualRoute.ToPath(), "Expected the page of the move.");
    }

    [TestMethod]
    public async Task A_navigation_that_a_move_supersedes_must_stop_waiting_before_the_move_shows_its_page()
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = _ => true;
        await host.Root.NavigateRouteAsync(this, "Login");
        await host.Root.NavigateRouteAsync(this, "Form");
        var pending = host.Root.NavigateRouteAsync(this, "Form/Physical/Leased").AsTask();
        var creation = new TaskCompletionSource();
        host.Plan.Hold = (_, request) => request.NameSegment.Name == "Login" ? creation.Task : null;

        var back = host.Root.GoBackAsync(this).AsTask();
        var response = await pending.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);
        var isMoveOpen = !back.IsCompleted;
        creation.SetResult();
        var moved = await back;

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation that waited to be given up.");
        Assert.IsTrue(isMoveOpen, "Expected it to be given up while the move had not shown its page.");
        Assert.IsTrue(moved.Success, "Expected the move to show its page.");
    }

    [TestMethod]
    [DataRow("Form/Mechanical", DisplayName = "by the selector")]
    [DataRow("Login", DisplayName = "by the region around it")]
    public async Task A_page_that_is_replaced_while_its_region_is_waited_for_must_give_the_navigation_up(string newer)
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = _ => true;
        await host.Root.NavigateRouteAsync(this, "Form");
        var failures = new List<NavigationFailedResponse>();
        host.Status.NavigationFailed += (_, failed) => failures.Add(failed);
        var pending = SelectorOf(host).NavigateRouteAsync(this, "Physical/Leased").AsTask();

        var shown = await host.Root.NavigateToAsync(this, host.Root.ParseRoute(newer));
        var response = await pending;

        Assert.IsTrue(shown.Success, "Expected the newer page to be shown.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected nobody to wait for the region of a page that was left.");
        Assert.IsEmpty(failures, "Expected no error about a page that the user left.");
        Assert.AreEqual(newer, host.Root.ActualRoute.ToPath(), "Expected the newer page to stay.");
        Assert.AreEqual(newer, host.Root.Journal.Current!.Path, "Expected the newer page to be recorded.");
    }

    [TestMethod]
    public async Task A_page_that_a_newer_navigation_shows_again_while_its_region_is_waited_for_must_give_the_navigation_up()
    {
        using var host = CreateHost();
        // The view of the page Form attaches its region only when the test says so, as a view that is laid out late
        host.Plan.ChildNavigatorType = segment => segment.Name switch
        {
            "Form" => null,
            _ => segment.Nested.Length > 0 ? typeof(FakeSelectorNavigator) : null
        };
        var form = host.Root.Region.Segment.Nested.Single(segment => segment.Name == "Form");
        var pending = host.Root.NavigateRouteAsync(this, "Form/Physical/Leased").AsTask();

        // A navigator that creates a view for every navigation shows the page again with a view of its own
        var newer = await host.Root.NavigateRouteAsync(this, host.Root.ParseRoute("Form").Take(1));
        host.Root.Region.Scope.CreateScope(host.Root, form, typeof(FakeSelectorNavigator));
        var response = await pending.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsTrue(newer.Success, "Expected the newer navigation to show the page.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation that waited for the region of the view before to be given up.");
        Assert.AreEqual(string.Empty, SelectorOf(host).Selected, "Expected no page of the route in the region of the new view.");
        Assert.AreEqual("Form", host.Root.ActualRoute.ToPath(), "Expected the route of the newer navigation to stay.");
    }

    [TestMethod]
    public async Task A_navigation_that_finds_the_item_selected_already_while_its_region_is_waited_for_must_not_give_the_navigation_up()
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = segment => segment.Name == "Physical";
        var pending = host.Root.NavigateRouteAsync(this, "Form/Physical/Leased").AsTask();

        // The page of the item is shown already, so this navigation changes nothing and the page stays the one that is waited for
        var selected = await SelectAsync(SelectorOf(host), "Physical");
        SelectorOf(host).AttachRegion("Physical");
        var response = await pending.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsTrue(selected.Success, "Expected the item to be selected.");
        Assert.IsTrue(response.Success, "Expected the rest of the route to be shown in the region of the page that stays.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.ActualRoute.ToPath(), "Expected the whole route to be shown.");
    }

    [TestMethod]
    public async Task A_route_below_a_page_that_is_shown_must_wait_for_the_region_of_the_page()
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = segment => segment.Name == "Physical";
        await host.Root.NavigateRouteAsync(this, "Form");
        await SelectAsync(SelectorOf(host), "Physical");

        var pending = host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Physical/Leased")).AsTask();
        SelectorOf(host).AttachRegion("Physical");
        var response = await pending;

        Assert.IsTrue(response.Success, "Expected the rest of the route to be shown in the region.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.ActualRoute.ToPath(), "Expected the whole route to be shown.");
    }

    [TestMethod]
    public async Task A_page_that_was_replaced_must_not_get_the_region_of_the_new_page()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Physical");
        var selector = SelectorOf(host);
        var reached = new ReachedPages(selector, isStartedOnScreen: true);
        await selector.NavigateRouteAsync(this, "Digital/Website");

        var region = await selector.WaitForChildNavigatorAsync(reached, CancellationToken.None);

        Assert.IsNull(region, "Expected the region of the new page to be left alone.");
    }

    [TestMethod]
    public async Task A_page_that_was_replaced_already_must_not_be_waited_for()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Physical");
        var selector = SelectorOf(host);
        var reached = new ReachedPages(selector, isStartedOnScreen: true);
        // The page of this item has no region, so nothing is announced after it is shown
        await SelectAsync(selector, "Mechanical");

        var wait = selector.WaitForChildNavigatorAsync(reached, CancellationToken.None).AsTask();

        Assert.IsTrue(wait.IsCompleted, "Expected nobody to wait for the region of a page that is gone.");
        Assert.IsNull(await wait, "Expected no region.");
    }

    [TestMethod]
    public async Task A_navigation_that_was_given_up_must_not_get_the_region_of_its_page()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Physical");
        var selector = SelectorOf(host);

        var region = await selector.WaitForChildNavigatorAsync(new ReachedPages(selector, isStartedOnScreen: true), new CancellationToken(true));

        Assert.IsNull(region, "Expected nothing to be shown for a navigation that was given up.");
    }

    [TestMethod]
    public async Task A_region_that_is_emptied_while_a_region_is_waited_for_must_give_the_navigation_up_at_once()
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = _ => true;
        await host.Root.NavigateRouteAsync(this, "Form");
        var pending = SelectorOf(host).NavigateRouteAsync(this, "Physical/Leased").AsTask();

        // Without the default item, so that the target ends above the pages of the items
        var emptied = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form").Take(1));
        var response = await pending.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsTrue(emptied.Success, "Expected the region of the selector to be emptied.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected nobody to wait for the region of a page that is gone.");
        Assert.AreEqual("Form", host.Root.ActualRoute.ToPath(), "Expected the page without the items.");
    }

    [TestMethod]
    public async Task A_move_to_a_page_that_the_selector_shows_again_must_empty_what_the_target_does_not_have()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form");
        await SelectAsync(SelectorOf(host), "Physical");
        await SelectorOf(host).NavigateRouteAsync(this, "Physical/Leased");
        await SelectorOf(host).NavigateRouteAsync(this, "Digital/Website");

        var response = await host.Root.GoAsync(this, -2);

        Assert.IsTrue(response.Success, "Expected the page of the entry to be shown.");
        Assert.AreEqual("Form/Physical", host.Root.ActualRoute.ToPath(), "Expected only what the entry has.");
        Assert.AreEqual("Form/Physical", host.Root.Journal.Current!.Path, "Expected the history to stand at the entry.");
    }

    [TestMethod]
    public async Task A_move_must_empty_what_a_region_inside_a_restored_region_shows_below_the_target()
    {
        using var host = CreateHost();
        host.Plan.ChildNavigatorType = segment => segment.Name switch
        {
            "Form" => typeof(FakeSelectorNavigator),
            "Physical" or "Leased" or "Digital" => typeof(FakeNavigator),
            _ => null
        };
        // A page that is shown already is skipped, so the region inside it is not looked for again
        host.Plan.Intercept = (navigator, request) => navigator.NavigatedName == request.NameSegment.Name
            ? new NavigationResult(request, isSkipped: true)
            : null;
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, "Form");
        await SelectAsync(SelectorOf(host), "Physical");
        await SelectorOf(host).NavigateRouteAsync(this, "Physical/Leased");
        await SelectorOf(host).NavigateRouteAsync(this, "Physical/Leased/Contract");
        await SelectorOf(host).NavigateRouteAsync(this, "Digital/Website");

        var response = await host.Root.GoAsync(this, -2);

        Assert.IsTrue(response.Success, "Expected the page of the entry to be shown.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.ActualRoute.ToPath(), "Expected only what the entry has.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.Journal.Current!.Path, "Expected the history to stand at the entry.");
    }

    [TestMethod]
    public async Task A_move_must_empty_what_the_controls_of_a_late_region_show_below_the_target()
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = segment => segment.Name == "Physical";
        await host.Root.NavigateRouteAsync(this, "Form");
        // Subscribed before the move waits, so the controls restore what they showed before the move goes on
        SelectorOf(host).ChildNavigatorChanged += (_, e) =>
        {
            if (e.NewNavigator is not FakeSelectorNavigator region) return;

            region.RestoreSelection("Leased");
            ((FakeSelectorNavigator)region.AttachRegion("Leased")).RestoreSelection("Contract");
        };
        var pending = host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Physical/Leased")).AsTask();

        SelectorOf(host).AttachRegion("Physical");
        var response = await pending.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsTrue(response.Success, "Expected the page of the target to be shown.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.ActualRoute.ToPath(), "Expected only what the target has.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.Journal.Current!.Path, "Expected the history to have it too.");
    }

    [TestMethod]
    public async Task A_dialog_of_a_page_whose_controls_restored_a_page_must_be_opened_over_the_page()
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = segment => segment.Name == "Physical";
        await host.Root.NavigateRouteAsync(this, "Form");
        await SelectAsync(SelectorOf(host), "Physical");
        ((FakeSelectorNavigator)SelectorOf(host).AttachRegion("Physical")).RestoreSelection("Leased");

        var response = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Physical/!Edit"));

        Assert.IsTrue(response.Success, "Expected the dialog to be opened.");
        Assert.AreEqual("Form/Physical/!Edit", host.Root.ActualRoute.ToPath(), "Expected the dialog over the page, without what the controls restored below it.");
    }

    [TestMethod]
    public async Task A_move_must_fail_when_what_the_target_does_not_have_cannot_be_emptied()
    {
        using var host = CreateHost();
        host.Plan.ChildNavigatorType = segment => segment.Name switch
        {
            "Form" => typeof(FakeSelectorNavigator),
            "Physical" or "Digital" => typeof(FakeNavigator),
            _ => null
        };
        await host.Root.NavigateRouteAsync(this, "Form");
        await SelectAsync(SelectorOf(host), "Physical");
        await SelectorOf(host).NavigateRouteAsync(this, "Physical/Leased");
        await SelectorOf(host).NavigateRouteAsync(this, "Digital/Website");

        var response = await host.Root.GoAsync(this, -2);

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the move to fail.");
        Assert.AreSequenceEqual(new[] { "The region that shows 'Form/Physical/Leased' cannot be emptied to show 'Form/Physical'" }, failed.Errors, "Expected the reason.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.ActualRoute.ToPath(), "Expected the page of the entry with what could not be taken away.");
        Assert.AreEqual("Form/Physical", host.Root.Journal.Current!.Path, "Expected the position at the entry whose page is shown.");
    }

    [TestMethod]
    [DataRow(false, DisplayName = "in a selector")]
    [DataRow(true, DisplayName = "in a region that creates its pages")]
    public async Task Going_back_to_a_dialog_must_empty_what_the_page_under_it_shows_since(bool isCreatedAnew)
    {
        using var host = CreateReportHost(isReportValueOptional: false);
        host.Plan.ChildNavigatorType = segment => segment.Name switch
        {
            "Form" => isCreatedAnew ? typeof(FakeNavigator) : typeof(FakeSelectorNavigator),
            "Report" => typeof(FakeNavigator),
            _ => null
        };
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, "Form/Report/1/!Note");
        await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Report/1/Details"));

        var response = await host.Root.GoBackAsync(this);

        Assert.IsTrue(response.Success, "Expected the dialog of the entry to be opened.");
        Assert.AreEqual("Form/Report/1/!Note", host.Root.ActualRoute.ToPath(), "Expected the dialog over the page of the entry, without what the page shows since.");
        Assert.AreEqual("Form/Report/1/!Note", host.Root.Journal.Current!.Path, "Expected the history to stand at the entry.");
    }

    [TestMethod]
    public async Task A_new_route_to_a_dialog_of_a_page_must_open_the_dialog_over_what_the_page_shows()
    {
        var (host, region) = await OpenReport(canClear: true);
        using var _ = host;

        var response = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Report/1/!Note"));

        Assert.IsTrue(response.Success, "Expected the dialog to be opened.");
        Assert.AreEqual(0, region.ClearCount, "Expected the page to keep what the user sees below it.");
        Assert.AreEqual("Form/Report/1/Details/!Note", host.Root.ActualRoute.ToPath(), "Expected the dialog over the pages that are shown.");
        Assert.AreEqual("Form/Report/1/Details/!Note", host.Root.Journal.Current!.Path, "Expected the history to have what is shown.");
    }

    [TestMethod]
    public async Task A_route_with_nothing_but_a_dialog_must_open_the_dialog_over_what_the_selector_shows_again()
    {
        var (host, region) = await OpenHiddenReport(canClear: true);
        using var _ = host;
        await SelectorOf(host).SelectByUserAsync("Report");
        var note = Routing.Route.Empty.Add(SelectorOf(host).Region.Segment.Nested.Single(segment => segment.Name == "Note"));

        var response = await host.Root.NavigateToAsync(this, note);

        Assert.IsTrue(response.Success, "Expected the dialog to be opened.");
        Assert.AreEqual(0, region.ClearCount, "Expected the page to keep what it shows, because the route names no page.");
        Assert.AreEqual("Form/Report/1/Details/!Note", host.Root.ActualRoute.ToPath(), "Expected the dialog over the pages that are shown.");
    }

    [TestMethod]
    public async Task Going_back_to_a_value_must_empty_what_the_page_shows_below_it_after_a_route_without_the_value()
    {
        using var host = CreateReportHost(isReportValueOptional: false);
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, "Form/Report/1");
        await SelectorOf(host).NavigateRouteAsync(this, "Report/1/Details");
        // The route gives no value, and the page keeps the one that it has
        await SelectAsync(SelectorOf(host), "Report");

        var response = await host.Root.GoBackAsync(this);

        Assert.IsTrue(response.Success, "Expected the page of the entry to be shown.");
        Assert.AreEqual("Form/Report/1", host.Root.ActualRoute.ToPath(), "Expected only what the entry has.");
        Assert.AreEqual("Form/Report/1", host.Root.Journal.Current!.Path, "Expected the history to stand at the entry.");
    }

    [TestMethod]
    public async Task A_route_without_the_value_of_the_page_that_the_selector_shows_must_keep_the_value_for_the_region_inside_the_page()
    {
        var (host, region) = await OpenReport(canClear: true);
        using var _ = host;

        // The route gives no value, and the page keeps the one that it has
        var response = await SelectAsync(SelectorOf(host), "Report");
        var details = await region.NavigateRouteAsync(this, "Details");

        Assert.IsTrue(response.Success, "Expected the page that is shown to stay.");
        Assert.AreEqual("Form/Report/1", SelectorOf(host).Route.ToPath(), "Expected the selector to keep the value of the page.");
        Assert.AreEqual("1", SelectorOf(host).Route.Data["ReportId"], "Expected the data of the page to keep its value.");
        Assert.AreEqual("Form/Report/1", region.RouteAround?.ToPath(), "Expected the region inside the page to have the value of the page.");
        Assert.IsTrue(details.Success, "Expected the region inside the page to go on with the value of the page.");
        Assert.AreEqual("Form/Report/1/Details", host.Root.ActualRoute.ToPath(), "Expected the page with its value and the page below it.");
    }

    [TestMethod]
    public async Task A_move_must_keep_what_a_page_shows_in_its_region_because_of_the_move()
    {
        using var host = CreateReportHost(isReportValueOptional: false);
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, "Form/Report/1/Details");
        var region = SelectorOf(host).ChildNavigator!;
        Task<NavigationResponse>? showing = null;
        // The page shows its own page Details again as soon as it has the value
        SelectorOf(host).ShownPageChanged += ShowDetails;

        var response = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Report/2"));
        var shown = await showing!.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsTrue(response.Success && shown.Success, "Expected the page of the value and the page below it to be shown.");
        Assert.AreEqual("Form/Report/2/Details", host.Root.ActualRoute.ToPath(), "Expected the page that was shown for the value to stay.");

        void ShowDetails(object? sender, EventArgs e)
        {
            SelectorOf(host).ShownPageChanged -= ShowDetails;
            showing = region.NavigateRouteAsync(this, "Details").AsTask();
        }
    }

    /// <summary>
    /// Opens Form/Mechanical, Form/Physical and Form/Physical/Leased, and then the item Mechanical again. The page of
    /// Physical, which is hidden then, opens the dialog Edit over the page Leased.
    /// </summary>
    private static async Task<(NavigationTestHost Host, FakeSelectorNavigator Physical, FakeDialogNavigator Dialog)> OpenDialogInHiddenPhysicalAsync()
    {
        var host = CreateHost();
        await host.Root.NavigateRouteAsync(typeof(SelectorRegionTests), "Form/Mechanical");
        await SelectAsync(SelectorOf(host), "Physical");
        var physical = (FakeSelectorNavigator)SelectorOf(host).ChildNavigator!;
        await physical.NavigateRouteAsync(typeof(SelectorRegionTests), "Leased");
        await SelectorOf(host).SelectByUserAsync("Mechanical");
        await physical.NavigateRouteAsync(typeof(SelectorRegionTests), "!Edit");
        var dialog = Assert.IsInstanceOfType<FakeDialogNavigator>(physical.LeafNavigator, "Expected the dialog over the pages of the hidden page.");
        return (host, physical, dialog);
    }

    [TestMethod]
    [DataRow(-1, "Form/Physical/Leased", DisplayName = "over the page of the entry")]
    [DataRow(-2, "Form/Physical", DisplayName = "over a page that the entry does not have")]
    public async Task Going_back_to_a_page_must_close_a_dialog_that_the_page_opened_while_it_was_hidden(int delta, string entry)
    {
        var (host, _, dialog) = await OpenDialogInHiddenPhysicalAsync();
        using var _ = host;

        var response = await host.Root.GoAsync(this, delta);

        Assert.IsTrue(response.Success, "Expected the page of the entry to be shown.");
        Assert.IsFalse(dialog.IsOpen, "Expected the dialog, which the entry does not have, not to stay on the screen.");
        Assert.AreEqual(entry, host.Root.ActualRoute.ToPath(), "Expected only what the entry has.");
        Assert.AreEqual(entry, host.Root.Journal.Current!.Path, "Expected the history to stand at the entry.");
    }

    [TestMethod]
    public async Task Going_back_to_a_page_whose_region_shows_no_page_must_close_a_dialog_that_the_page_opened_while_it_was_hidden()
    {
        using var host = CreateReportHost(isReportValueOptional: false);
        await host.Root.NavigateRouteAsync(this, "Form/Report/1");
        var region = SelectorOf(host).ChildNavigator!;
        await SelectorOf(host).SelectByUserAsync("Mechanical");
        await region.NavigateRouteAsync(this, "!Note");
        var dialog = Assert.IsInstanceOfType<FakeDialogNavigator>(region.ChildNavigator, "Expected the dialog over the region.");

        var response = await host.Root.GoBackAsync(this);

        Assert.IsTrue(response.Success, "Expected the page of the entry to be shown.");
        Assert.IsFalse(dialog.IsOpen, "Expected the dialog, which the entry does not have, not to stay on the screen.");
        Assert.AreEqual("Form/Report/1", host.Root.ActualRoute.ToPath(), "Expected only what the entry has.");
    }

    [TestMethod]
    public async Task Going_back_to_a_page_must_fail_when_a_dialog_that_the_page_opened_while_it_was_hidden_does_not_close()
    {
        var (host, _, dialog) = await OpenDialogInHiddenPhysicalAsync();
        using var _ = host;
        dialog.RefusesToClose = true;

        var response = await host.Root.GoBackAsync(this);

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the move to fail.");
        Assert.AreSequenceEqual(new[] { "The dialog 'Edit' did not close" }, failed.Errors, "Expected the reason.");
        Assert.AreEqual("Form/Physical/Leased/!Edit", host.Root.ActualRoute.ToPath(), "Expected the dialog that stays on the screen to stay in the route.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.Journal.Current!.Path, "Expected the position at the entry whose page is shown.");
    }

    [TestMethod]
    public async Task A_dialog_that_a_page_opens_when_a_move_closes_the_one_before_must_stay_in_the_route()
    {
        var (host, physical, dialog) = await OpenDialogInHiddenPhysicalAsync();
        using var _ = host;
        var region = dialog.Parent!;
        region.ChildNavigatorChanged += Reopen;

        var response = await host.Root.GoBackAsync(this);

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the move to be given up.");
        Assert.IsTrue(Assert.IsInstanceOfType<FakeDialogNavigator>(host.Root.LeafNavigator, "Expected the newer dialog over the page.").IsOpen, "Expected the newer dialog to stay open.");
        Assert.AreEqual("Form/Physical/Leased/!Edit", host.Root.ActualRoute.ToPath(), "Expected the route to have the dialog that is on the screen.");

        async void Reopen(object? sender, NavigatorChangedEventArgs e)
        {
            if (e.OldNavigator is not FakeDialogNavigator) return;

            region.ChildNavigatorChanged -= Reopen;
            await physical.NavigateRouteAsync(this, "!Edit");
        }
    }

    [TestMethod]
    [DataRow("Form/Report/1", DisplayName = "over a region that shows no page")]
    [DataRow("Form/Report/1/Details", DisplayName = "over a page in the region")]
    public async Task A_dialog_of_a_route_must_take_the_place_of_a_dialog_that_the_page_of_the_route_opened_while_it_was_hidden(string shown)
    {
        using var host = CreateReportHost(isReportValueOptional: false);
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, shown);
        var region = SelectorOf(host).ChildNavigator!;
        await SelectorOf(host).SelectByUserAsync("Mechanical");
        await region.NavigateRouteAsync(this, "!Note");
        var dialog = Assert.IsInstanceOfType<FakeDialogNavigator>(region.ChildNavigator, "Expected the dialog over the region.");

        var response = await SelectorOf(host).NavigateRouteAsync(this, "Report/1/!Note");

        Assert.IsTrue(response.Success, "Expected the dialog of the route to be opened.");
        Assert.IsFalse(dialog.IsOpen, "Expected the dialog before to be closed.");
        Assert.IsTrue(Assert.IsInstanceOfType<FakeDialogNavigator>(host.Root.LeafNavigator, "Expected a dialog over the page.").IsOpen, "Expected the dialog of the route to be open.");
        Assert.AreEqual("Form/Report/1/!Note", host.Root.ActualRoute.ToPath(), "Expected one dialog in the route.");
    }

    [TestMethod]
    public async Task A_dialog_of_a_page_that_the_selector_shows_again_must_be_opened_over_the_page()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Physical/Leased");
        await SelectorOf(host).NavigateRouteAsync(this, "Digital/Website");

        var response = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Physical/!Edit"));

        Assert.IsTrue(response.Success, "Expected the dialog to be opened.");
        Assert.AreEqual("Form/Physical/!Edit", host.Root.ActualRoute.ToPath(), "Expected the dialog over the page, without what the page showed when it was hidden.");
    }

    [TestMethod]
    public async Task A_dialog_of_a_page_that_is_shown_already_inside_a_page_that_the_selector_shows_again_must_be_opened_over_the_page()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Physical/Leased/Contract");
        await SelectorOf(host).NavigateRouteAsync(this, "Digital/Website");

        var response = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Physical/Leased/!Edit"));

        Assert.IsTrue(response.Success, "Expected the dialog to be opened.");
        Assert.AreEqual("Form/Physical/Leased/!Edit", host.Root.ActualRoute.ToPath(), "Expected the dialog over the page, without what the page inside it showed when it was hidden.");
    }

    [TestMethod]
    public async Task A_dialog_that_is_opened_while_the_item_of_its_page_is_selected_must_be_over_that_page()
    {
        using var host = CreateReportHost(isReportValueOptional: false);
        await host.Root.NavigateRouteAsync(this, "Form/Mechanical");
        Task<NavigationResponse>? opening = null;
        // A handler of the selection, which the control calls before the selector records the page
        SelectorOf(host).Selecting = _ => opening = SelectorOf(host).NavigateRouteAsync(this, "!Note").AsTask();

        var response = await SelectorOf(host).NavigateRouteAsync(this, "Report/1");
        var opened = await opening!;
        var shown = host.Root.ActualRoute.ToPath();
        host.Plan.Alive.OfType<FakeDialogNavigator>().Single().CloseByUser();

        Assert.IsTrue(response.Success && opened.Success, "Expected the page and the dialog to be shown.");
        Assert.AreEqual("Form/Report/1/!Note", shown, "Expected the dialog over the page whose selection opened it.");
        Assert.AreEqual("Form/Report/1", host.Root.ActualRoute.ToPath(), "Expected the page below the dialog.");
        Assert.AreEqual("Form/Report/1", host.Root.Journal.Current!.Path, "Expected the history to move back to the page.");
    }

    [TestMethod]
    public async Task A_dialog_that_is_opened_while_the_region_of_a_page_is_waited_for_must_not_get_the_rest_of_the_route()
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = segment => segment.Name == "Physical";
        await host.Root.NavigateRouteAsync(this, "Form");
        var pending = host.Root.NavigateRouteAsync(this, "Form/Physical/Leased").AsTask();

        var dialog = await SelectorOf(host).NavigateRouteAsync(this, "!Note");
        var response = await pending.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsTrue(dialog.Success, "Expected the dialog to be opened.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation that waited for the region to be given up.");
        Assert.AreEqual("Form/Physical/!Note", host.Root.ActualRoute.ToPath(), "Expected the dialog over the page and nothing inside the dialog.");
    }

    [TestMethod]
    public async Task A_region_that_a_page_attaches_while_a_dialog_is_open_over_it_must_not_replace_the_dialog()
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = segment => segment.Name == "Physical";
        await host.Root.NavigateRouteAsync(this, "Form");
        await SelectAsync(SelectorOf(host), "Physical");
        await SelectorOf(host).NavigateRouteAsync(this, "!Note");

        SelectorOf(host).AttachRegion("Physical");

        Assert.IsInstanceOfType<FakeDialogNavigator>(SelectorOf(host).ChildNavigator, "Expected the dialog to stay over the page.");
        Assert.AreEqual("Form/Physical/!Note", host.Root.ActualRoute.ToPath(), "Expected the dialog over the page.");
    }

    [TestMethod]
    public async Task A_region_that_a_page_attached_while_a_dialog_was_open_over_it_must_be_the_region_of_the_page_after_the_dialog_closed()
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = segment => segment.Name == "Physical";
        await host.Root.NavigateRouteAsync(this, "Form");
        await SelectAsync(SelectorOf(host), "Physical");
        await SelectorOf(host).NavigateRouteAsync(this, "!Note");
        var dialog = (FakeDialogNavigator)SelectorOf(host).ChildNavigator!;
        var region = SelectorOf(host).AttachRegion("Physical");

        dialog.CloseByUser();

        Assert.AreSame(region, SelectorOf(host).ChildNavigator, "Expected the region of the page under the closed dialog.");
        Assert.AreEqual("Form/Physical", host.Root.ActualRoute.ToPath(), "Expected the page without the dialog.");
    }

    [TestMethod]
    public async Task Going_back_to_a_page_must_empty_what_the_page_showed_in_its_region_while_a_dialog_was_open_over_it()
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = segment => segment.Name == "Physical";
        await host.Root.NavigateRouteAsync(this, "Form");
        await SelectAsync(SelectorOf(host), "Physical");
        await SelectorOf(host).NavigateRouteAsync(this, "!Note");
        // The page is laid out under the dialog and shows its own page in its region
        var region = SelectorOf(host).AttachRegion("Physical");
        await region.NavigateRouteAsync(this, "Owned");

        var response = await host.Root.GoBackAsync(this);

        Assert.IsTrue(response.Success, "Expected the page of the entry to be shown.");
        Assert.AreEqual("Form/Physical", host.Root.ActualRoute.ToPath(), "Expected only what the entry has.");
        Assert.AreEqual("Form/Physical", host.Root.Journal.Current!.Path, "Expected the history to stand at the entry.");
    }

    [TestMethod]
    public async Task Going_back_to_a_page_must_fail_when_what_the_page_showed_in_its_region_while_a_dialog_was_open_over_it_cannot_be_emptied()
    {
        using var host = CreateHost();
        host.Plan.ChildNavigatorType = segment => segment.Name switch
        {
            "Form" => typeof(FakeSelectorNavigator),
            "Physical" => typeof(FakeNavigator),
            _ => null
        };
        host.Plan.AttachesLate = segment => segment.Name == "Physical";
        await host.Root.NavigateRouteAsync(this, "Form");
        await SelectAsync(SelectorOf(host), "Physical");
        await SelectorOf(host).NavigateRouteAsync(this, "!Note");
        var region = SelectorOf(host).AttachRegion("Physical");
        await region.NavigateRouteAsync(this, "Owned");

        var response = await host.Root.GoBackAsync(this);

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the move to fail.");
        Assert.AreSequenceEqual(new[] { "The region that shows 'Form/Physical/Owned' cannot be emptied to show 'Form/Physical'" }, failed.Errors, "Expected the reason.");
    }

    /// <summary>
    /// Opens the page Form with the dialog Note over it. The page attaches its region only after that, as a page does
    /// whose content is loaded later.
    /// </summary>
    private static async Task<(NavigationTestHost Host, FakeDialogNavigator Dialog, FakeSelectorNavigator Region)> OpenFormUnderDialogAsync()
    {
        var host = CreateHost();
        var navigatorType = host.Plan.ChildNavigatorType;
        host.Plan.ChildNavigatorType = _ => null;
        await host.Root.NavigateRouteAsync(typeof(SelectorRegionTests), "Form/!Note");
        var dialog = Assert.IsInstanceOfType<FakeDialogNavigator>(host.Root.ChildNavigator, "Expected the dialog over the page.");
        host.Plan.ChildNavigatorType = navigatorType;
        return (host, dialog, (FakeSelectorNavigator)((FakeNavigator)host.Root).AttachRegion());
    }

    [TestMethod]
    public async Task A_region_that_a_page_without_a_selector_attaches_while_a_dialog_is_open_over_it_must_not_replace_the_dialog()
    {
        var (host, dialog, region) = await OpenFormUnderDialogAsync();
        using var _ = host;

        Assert.AreSame(dialog, host.Root.ChildNavigator, "Expected a dialog that stays on the screen to stay over the page.");
        Assert.AreEqual("Form/!Note", host.Root.ActualRoute.ToPath(), "Expected the dialog in the route.");
        Assert.AreEqual("Form", region.Route.ToPath(), "Expected the region to have the route of its page.");
    }

    [TestMethod]
    public async Task A_region_that_a_page_without_a_selector_attached_while_a_dialog_was_open_over_it_must_be_the_region_of_the_page_after_the_dialog_closed()
    {
        var (host, dialog, region) = await OpenFormUnderDialogAsync();
        using var _ = host;
        await region.NavigateRouteAsync(this, "Physical/Leased");

        dialog.CloseByUser();

        Assert.AreSame(region, host.Root.ChildNavigator, "Expected the region of the page under the closed dialog.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.ActualRoute.ToPath(), "Expected what the page shows in its region.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.Journal.Current!.Path, "Expected the history to have it too.");
    }

    [TestMethod]
    public async Task A_dialog_that_opens_when_another_one_closes_must_stay_over_the_region_that_the_page_attached_under_them()
    {
        var (host, dialog, region) = await OpenFormUnderDialogAsync();
        using var _ = host;
        await region.NavigateRouteAsync(this, "Physical/Leased");
        Task<NavigationResponse>? opening = null;
        host.Root.ChildNavigatorChanged += (_, e) =>
        {
            if (e.NewNavigator is null) opening ??= host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/!Note")).AsTask();
        };

        dialog.CloseByUser();
        var opened = await opening!;
        var routeUnderDialog = host.Root.ActualRoute.ToPath();
        var next = host.Root.ChildNavigator as FakeDialogNavigator;
        next?.CloseByUser();

        Assert.IsTrue(opened.Success, "Expected the next dialog to open.");
        Assert.AreEqual("Form/!Note", routeUnderDialog, "Expected the dialog that is on the screen in the route.");
        Assert.IsNotNull(next, "Expected the dialog to be what is over the page, and not the region under it.");
        Assert.AreSame(region, host.Root.ChildNavigator, "Expected the region of the page once no dialog is open over it.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.ActualRoute.ToPath(), "Expected what the page shows in its region.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.Journal.Current!.Path, "Expected the history to have it too.");
    }

    [TestMethod]
    [DataRow("Physical/Leased", true, DisplayName = "that the history has")]
    [DataRow("Physical/Leased", false, DisplayName = "that was opened meanwhile")]
    [DataRow("Report/5/Details", false, DisplayName = "that was opened meanwhile, over the page of a value")]
    [DataRow(null, false, DisplayName = "that was opened meanwhile, over an empty region")]
    public async Task A_route_that_fails_after_it_closed_a_dialog_must_leave_the_history_at_what_the_page_showed_under_the_dialog(string? below, bool isDialogRecorded)
    {
        var rules = new TaskCompletionSource<bool>();
        using var host = CreateHost(rules: new GatedAuthorizationService(route => route.ToPath() == "Login" ? rules.Task : null));
        host.Plan.Intercept = (_, request) => request.NameSegment.Name == "Login" ? new NavigationResult("The page cannot be created") : null;
        // The page attaches its region only under the dialog
        host.Plan.ChildNavigatorType = _ => null;
        await host.Root.NavigateRouteAsync(this, "Form/!Note");
        if (!isDialogRecorded) ((FakeDialogNavigator)host.Root.ChildNavigator!).CloseByUser();
        var note = Routing.Route.Empty.Add(host.Root.Route.LastNamedSegment!.NameSegment.Nested.Single(segment => segment.Name == "Note"));
        var changes = new List<RouteChangedEventArgs>();
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (_, e) => changes.Add(e);
        var leaving = host.Root.NavigateRouteAsync(this, "Login").AsTask();
        if (!isDialogRecorded) await host.Root.NavigateRouteAsync(this, note);
        host.Plan.ChildNavigatorType = segment => segment.NestedAfterData.Any(nested => nested is not DialogSegment) ? typeof(FakeSelectorNavigator) : null;
        var region = ((FakeNavigator)host.Root).AttachRegion();
        if (below is not null) await region.NavigateRouteAsync(this, below);
        var dialogs = OpenDialogs(host);

        rules.SetResult(true);
        var response = await leaving;

        var shown = below is null ? "Form" : $"Form/{below}";
        Assert.AreSequenceEqual(new[] { "Note" }, dialogs, "Expected the dialog over the page while the route waits for the rules.");
        Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the page not to be created.");
        Assert.IsEmpty(OpenDialogs(host), "Expected the dialog to be closed, as its page was to be replaced.");
        Assert.AreEqual(shown, host.Root.ActualRoute.ToPath(), "Expected the page with what its region shows.");
        Assert.AreEqual(shown, host.Root.Journal.Current!.Path, "Expected the history to stand at what is shown.");
        Assert.AreEqual(below is null ? 0 : 1, host.Root.Journal.CurrentIndex, "Expected only the page before it.");
        var change = Assert.ContainsSingle(changes, "Expected one announcement.");
        Assert.AreEqual(shown, change.Response!.Route.ToPath(), "Expected what is shown to be announced.");
        Assert.AreSame(region.LeafNavigator, change.Navigator, "Expected the region that is the innermost one now.");
    }

    [TestMethod]
    public async Task A_route_that_fails_after_it_replaced_a_page_that_was_shown_with_a_dialog_meanwhile_must_record_what_it_shows()
    {
        var rules = new TaskCompletionSource<bool>();
        using var host = CreateHost(rules: new GatedAuthorizationService(route => route.ToPath() == "Form/Physical/Leased" ? rules.Task : null));
        host.Plan.Loading = segment => segment.Name == "Physical" ? Task.FromException(new TimeoutException("The view of 'Physical' was not loaded.")) : null;
        var changes = new List<RouteChangedEventArgs>();
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (_, e) => changes.Add(e);
        var leaving = host.Root.NavigateRouteAsync(this, "Form/Physical/Leased").AsTask();
        var opened = await host.Root.NavigateRouteAsync(this, "Login/!Help");

        rules.SetResult(true);
        var response = await leaving;

        Assert.IsTrue(opened.Success, "Expected the page with its dialog while the route waits for the rules.");
        Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the item not to be shown.");
        Assert.IsEmpty(OpenDialogs(host), "Expected the dialog to be closed, as its page was replaced.");
        Assert.AreEqual("Form", host.Root.ActualRoute.ToPath(), "Expected the page that the route showed before it failed.");
        Assert.AreSequenceEqual(new[] { "Form" }, Paths(host), "Expected the page that is shown, not the one that it replaced.");
        Assert.AreSame(response, Assert.ContainsSingle(changes, "Expected one announcement.").Response, "Expected the listeners to hear of the failure.");
    }

    [TestMethod]
    public async Task A_dialog_of_a_page_that_fails_must_give_the_region_under_it_back_when_the_user_closes_it()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Physical/Leased");
        var region = host.Root.ChildNavigator;
        Task<NavigationResponse>? opening = null;
        FakeDialogNavigator? dialog = null;
        host.Plan.Intercept = (navigator, request) =>
        {
            if (request.NameSegment.Name != "Login") return null;
            // The view model of the page opens the dialog before the creation of the page fails
            opening = navigator.NavigateRouteAsync(this, Routing.Route.Empty.Add(request.NameSegment.Nested.Single())).AsTask();
            dialog = (FakeDialogNavigator)navigator.ChildNavigator!;
            dialog.RefusesToClose = true;
            return new NavigationResult("The page cannot be created");
        };

        await host.Root.NavigateRouteAsync(this, "Login");
        await opening!;
        var routeUnderDialog = host.Root.ActualRoute.ToPath();
        dialog!.CloseByUser();

        Assert.AreEqual("Form/!Help", routeUnderDialog, "Expected the dialog that refused to close over the page that stays.");
        Assert.AreSame(region, host.Root.ChildNavigator, "Expected the region of the page that stays.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.ActualRoute.ToPath(), "Expected what the page shows in its region.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.Journal.Current!.Path, "Expected the history to have it too.");
    }

    [TestMethod]
    public async Task Going_back_from_a_dialog_must_close_it_and_empty_what_a_page_without_a_selector_showed_under_it()
    {
        var (host, dialog, region) = await OpenFormUnderDialogAsync();
        using var _ = host;
        await region.NavigateRouteAsync(this, "Physical/Leased");

        var response = await host.Root.GoBackAsync(this);

        Assert.IsTrue(response.Success, "Expected the page of the entry to be shown.");
        Assert.IsFalse(dialog.IsOpen, "Expected the dialog not to stay on the screen.");
        Assert.AreEqual(string.Empty, region.Selected, "Expected the region to be emptied of what the entry does not have.");
        Assert.AreEqual("Form", host.Root.ActualRoute.ToPath(), "Expected only what the entry has.");
        Assert.AreEqual("Form", host.Root.Journal.Current!.Path, "Expected the history to stand at the entry.");
    }

    [TestMethod]
    public async Task A_page_that_replaces_a_page_under_a_dialog_must_not_get_the_region_of_the_page_before()
    {
        var (host, dialog, _) = await OpenFormUnderDialogAsync();
        using var _ = host;

        var response = await host.Root.NavigateRouteAsync(this, "Login");

        Assert.IsTrue(response.Success, "Expected the page to be shown.");
        Assert.IsFalse(dialog.IsOpen, "Expected the dialog of the page before to be closed.");
        Assert.IsNull(host.Root.ChildNavigator, "Expected no region inside a page that has none.");
        Assert.AreEqual("Login", host.Root.ActualRoute.ToPath(), "Expected the new page.");
    }

    /// <summary>
    /// Does what a region does when its control has a selection already: it takes the page of the selection as shown.
    /// </summary>
    private static void RestoreShown(Navigator region, string name)
     => region.TryRestoreShown(region.Region.Segment.NestedAfterData.Single(s => s.Name == name));

    [TestMethod]
    public async Task A_region_that_is_attached_under_a_dialog_must_keep_the_page_that_its_control_shows_in_the_route_of_its_page()
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = segment => segment.Name == "Physical";
        await host.Root.NavigateRouteAsync(this, "Form");
        await SelectAsync(SelectorOf(host), "Physical");
        await SelectorOf(host).NavigateRouteAsync(this, "!Note");
        var dialog = (FakeDialogNavigator)SelectorOf(host).ChildNavigator!;
        var region = SelectorOf(host).AttachRegion("Physical");
        RestoreShown(region, "Leased");

        dialog.CloseByUser();

        Assert.AreEqual("Form/Physical/Leased", host.Root.ActualRoute.ToPath(), "Expected the page that the region shows below the page around it.");
    }

    [TestMethod]
    public async Task A_region_that_is_attached_while_its_page_is_hidden_must_keep_the_page_that_its_control_shows_when_the_page_is_selected()
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = segment => segment.Name == "Digital";
        await host.Root.NavigateRouteAsync(this, "Form/Physical");
        RestoreShown(SelectorOf(host).AttachRegion("Digital"), "Website");

        var response = await SelectorOf(host).SelectByUserAsync("Digital");

        Assert.IsTrue(response.Success, "Expected the item to be selected.");
        Assert.AreEqual("Form/Digital/Website", host.Root.ActualRoute.ToPath(), "Expected the page that the region shows, and no default page over it.");
        Assert.AreEqual("Form/Digital/Website", host.Root.Journal.Current!.Path, "Expected the history to have it too.");
    }

    [TestMethod]
    public async Task A_region_that_is_attached_while_its_page_is_hidden_must_get_the_value_that_the_page_was_shown_for()
    {
        using var host = CreateHost();
        // The page of Report has a region too, for the page below its value
        host.Plan.ChildNavigatorType = segment => segment.NestedAfterData.Length > 0 ? typeof(FakeSelectorNavigator) : null;
        host.Plan.AttachesLate = segment => segment.Name == "Report";
        await host.Root.NavigateRouteAsync(this, "Form/Report/1");
        var selector = SelectorOf(host);
        await selector.SelectByUserAsync("Mechanical");
        RestoreShown(selector.AttachRegion("Report"), "Details");

        var response = await selector.NavigateRouteAsync(selector, "Report/1");

        Assert.IsTrue(response.Success, "Expected the page to be shown.");
        Assert.AreEqual("Form/Report/1/Details", host.Root.ActualRoute.ToPath(), "Expected the page that the region shows below the value.");
        Assert.AreEqual("Form/Report/1/Details", host.Root.Journal.Current!.Path, "Expected the history to have it too.");
    }

    [TestMethod]
    public async Task A_region_that_is_attached_inside_a_hidden_page_must_get_the_route_of_its_own_page()
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = _ => true;
        await host.Root.NavigateRouteAsync(this, "Form/Mechanical");
        var hidden = (FakeSelectorNavigator)SelectorOf(host).AttachRegion("Physical");

        var inner = hidden.AttachRegion("Leased");
        RestoreShown(inner, "Contract");

        Assert.AreEqual("Form/Physical/Leased/Contract", inner.Route.ToPath(), "Expected the route through the hidden page, not through the page that is shown.");
        Assert.AreEqual("Form/Mechanical", host.Root.ActualRoute.ToPath(), "Expected the page that is shown to stay the one of the route.");
    }

    [TestMethod]
    public async Task A_selected_item_whose_region_shows_a_page_when_it_is_attached_late_must_answer_with_that_page()
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = segment => segment.Name == "Physical";
        await host.Root.NavigateRouteAsync(this, "Form/Mechanical");
        // Subscribed before the selection waits, so the region shows its page before the selection goes on
        SelectorOf(host).ChildNavigatorChanged += (_, e) =>
        {
            if (e.NewNavigator is { } region) RestoreShown(region, "Leased");
        };
        var finished = new List<NavigationResponse>();
        host.Status.NavigationFinished += (_, response) => finished.Add(response);
        var pending = SelectorOf(host).SelectByUserAsync("Physical").AsTask();

        SelectorOf(host).AttachRegion("Physical");
        var response = await pending;

        Assert.IsTrue(response.Success, "Expected the item to be selected.");
        Assert.AreEqual("Form/Physical/Leased", response.Route.ToPath(), "Expected the page that the region shows.");
        Assert.AreEqual("Form/Physical/Leased", finished.Single().Route.ToPath(), "Expected the announced route to have it too.");
    }

    [TestMethod]
    public async Task A_selection_from_another_thread_must_read_a_late_region_after_its_control_has_restored_it()
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = segment => segment.Name == "Physical";
        await host.Root.NavigateRouteAsync(this, "Form/Mechanical");
        var dispatcher = host.Services.GetRequiredService<ImmediateDispatcher>();
        // The selection is made on another thread, and goes on there when the region is attached
        dispatcher.HasThreadAccess = false;
        var pending = SelectorOf(host).SelectByUserAsync("Physical").AsTask();
        var restored = new TaskCompletionSource();
        // The next work of the selection for the thread of the user interface runs after the control has restored what
        // it showed, as the thread runs it after the attaching of the region
        dispatcher.HoldNextAction = restored.Task;

        var region = SelectorOf(host).AttachRegion("Physical");
        var isAsked = SpinWait.SpinUntil(() => dispatcher.HoldNextAction is null, TimeSpan.FromSeconds(10));
        // The control restores what it showed on the thread of the user interface
        dispatcher.HasThreadAccess = true;
        RestoreShown(region, "Leased");
        restored.SetResult();
        var response = await pending.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsTrue(isAsked, "Expected the selection to go on once the region was attached.");
        Assert.IsTrue(response.Success, "Expected the item to be selected.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.ActualRoute.ToPath(), "Expected the page that the region shows, and no default page over it.");
    }

    [TestMethod]
    public async Task A_selection_from_another_thread_whose_item_is_left_and_selected_again_while_its_region_is_read_must_be_given_up()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Physical");
        var dispatcher = host.Services.GetRequiredService<ImmediateDispatcher>();
        var selector = SelectorOf(host);
        var read = new TaskCompletionSource();
        // The work that reads the region, which is the next for the thread of the user interface once the item is
        // recorded as shown, waits in the queue of that thread
        void HoldRead(object? sender, EventArgs args)
        {
            selector.ShownPageChanged -= HoldRead;
            dispatcher.HoldNextAction = read.Task;
        }

        selector.ShownPageChanged += HoldRead;
        dispatcher.HasThreadAccess = false;
        var pending = selector.SelectByUserAsync("Physical").AsTask();
        var isWaiting = dispatcher.HoldNextAction is null && !pending.IsCompleted;

        // The user goes to another item and back meanwhile, on the thread of the user interface
        dispatcher.HasThreadAccess = true;
        await selector.SelectByUserAsync("Digital");
        await selector.SelectByUserAsync("Physical");
        read.SetResult();
        var response = await pending.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsTrue(isWaiting, "Expected the selection to wait for the thread to read the region.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the selection of the page that was replaced to be given up.");
        Assert.AreEqual("Form/Physical/Owned", host.Root.ActualRoute.ToPath(), "Expected the page of the newer selection.");
    }

    [TestMethod]
    [DataRow("Digital", "Form/Digital", "Form/Digital/Domain")]
    [DataRow("Digital,Physical", "Form/Physical", "Form/Physical/Owned")]
    public async Task A_selection_from_another_thread_that_finds_its_item_selected_must_be_given_up_when_the_item_is_left_before_it_goes_on(
        string items,
        string recorded,
        string shown
    )
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Physical");
        var dispatcher = host.Services.GetRequiredService<ImmediateDispatcher>();
        var selector = SelectorOf(host);
        // The user selects other items after the thread of the user interface has found the item of the selection
        // selected already
        dispatcher.AfterNextFunction = async () =>
        {
            foreach (var item in items.Split(',')) await selector.SelectByUserAsync(item);
        };
        dispatcher.HasThreadAccess = false;

        var response = await selector.SelectByUserAsync("Physical").AsTask().WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the selection of the page that was replaced to be given up.");
        Assert.AreEqual(recorded, selector.Route.ToPath(), "Expected the page of the newer selection to stay recorded.");
        Assert.AreEqual(shown, host.Root.ActualRoute.ToPath(), "Expected the page of the newer selection.");
    }

    [TestMethod]
    public async Task A_selection_from_another_thread_whose_item_is_left_before_it_goes_on_must_be_given_up()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Mechanical");
        var dispatcher = host.Services.GetRequiredService<ImmediateDispatcher>();
        var selector = SelectorOf(host);
        // The user selects another item right after the thread of the user interface has selected the item
        dispatcher.AfterNextFunction = async () => await selector.SelectByUserAsync("Digital");
        dispatcher.HasThreadAccess = false;

        var response = await selector.SelectByUserAsync("Physical").AsTask().WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the selection of the page that was replaced to be given up.");
        Assert.AreEqual("Form/Digital/Domain", host.Root.ActualRoute.ToPath(), "Expected the page of the newer selection.");
    }

    [TestMethod]
    public async Task A_selection_that_finds_its_item_selected_by_one_that_has_not_gone_on_must_not_be_given_up()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Mechanical");
        host.Plan.AttachesLate = segment => segment.Name == "Physical";
        var dispatcher = host.Services.GetRequiredService<ImmediateDispatcher>();
        var selector = SelectorOf(host);
        Task<NavigationResponse>? again = null;
        // The user selects the item again right after the thread of the user interface has selected it
        dispatcher.AfterNextFunction = () =>
        {
            again = selector.SelectByUserAsync("Physical").AsTask();
            return Task.CompletedTask;
        };
        // Both go on once the region is attached, one after the other as on the thread of the user interface: at the
        // same time the newer one would give up the other one at the default page of the item
        var thread = new QueuedSynchronizationContext();
        dispatcher.HasThreadAccess = false;
        Task<NavigationResponse>? first = null;
        thread.Run(() => first = selector.SelectByUserAsync("Physical").AsTask());

        // The page attaches its region on the thread of the user interface
        dispatcher.HasThreadAccess = true;
        selector.AttachRegion("Physical");
        var ended = Task.WhenAll(first!, again!);
        while (!ended.IsCompleted && thread.TryRunNext(TimeSpan.FromSeconds(10), TestContext.CancellationToken)) { }
        var responses = await ended.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsTrue(responses[0].Success, "Expected the item to be selected.");
        Assert.IsTrue(responses[1].Success, "Expected the page that stays selected not to count as replaced.");
        Assert.AreEqual("Form/Physical/Owned", host.Root.ActualRoute.ToPath(), "Expected the default page of the item.");
    }

    [TestMethod]
    [DataRow("Form/Report/1", DisplayName = "the item selected already")]
    [DataRow("Form/Mechanical", DisplayName = "the item selected by the older navigation")]
    public async Task A_navigation_from_another_thread_must_be_given_up_when_its_page_gets_another_value_before_it_goes_on(string start)
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, start);
        var dispatcher = host.Services.GetRequiredService<ImmediateDispatcher>();
        var selector = SelectorOf(host);
        // The page gets another value right after the thread of the user interface has shown or found it for the first one
        dispatcher.AfterNextFunction = async () => await selector.NavigateRouteAsync(selector, "Report/2");
        dispatcher.HasThreadAccess = false;

        var response = await selector.NavigateRouteAsync(selector, "Report/1").AsTask().WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation to the value that was replaced to be given up.");
        Assert.AreEqual("Form/Report/2", host.Root.ActualRoute.ToPath(), "Expected the value of the newer navigation.");
    }

    [TestMethod]
    public async Task A_selection_from_another_thread_whose_item_is_left_once_its_region_is_read_must_not_go_on_in_that_region()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Physical/Leased");
        var selector = SelectorOf(host);
        await selector.SelectByUserAsync("Mechanical");
        var dispatcher = host.Services.GetRequiredService<ImmediateDispatcher>();
        // The user selects another item after the next work of the selection for the thread of the user interface, which
        // reads the region inside the page of the item
        selector.Selecting = _ =>
        {
            selector.Selecting = null;
            dispatcher.AfterNextFunction = async () => await selector.SelectByUserAsync("Digital");
        };
        dispatcher.HasThreadAccess = false;

        var response = await selector.SelectByUserAsync("Physical").AsTask().WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the selection of the page that was replaced to be given up.");
        Assert.AreEqual("Form/Digital/Domain", host.Root.ActualRoute.ToPath(), "Expected the page of the newer selection, and not the region of the page that was left.");
    }

    /// <summary>
    /// Opens the dialog Note over the page Physical, which then attaches its region under the dialog and shows its page
    /// Owned there.
    /// </summary>
    private static async Task ShowPageUnderDialogAsync(NavigationTestHost host)
    {
        host.Plan.AttachesLate = segment => segment.Name == "Physical";
        await host.Root.NavigateRouteAsync(typeof(SelectorRegionTests), "Form");
        await SelectAsync(SelectorOf(host), "Physical");
        await SelectorOf(host).NavigateRouteAsync(typeof(SelectorRegionTests), "!Note");
        var region = SelectorOf(host).AttachRegion("Physical");
        await region.NavigateRouteAsync(typeof(SelectorRegionTests), "Owned");
    }

    [TestMethod]
    public async Task A_dialog_that_replaces_a_dialog_of_a_page_must_not_be_opened_over_what_the_page_showed_under_the_dialog_before()
    {
        using var host = CreateHost();
        await ShowPageUnderDialogAsync(host);

        var response = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Physical/!Edit"));

        Assert.IsTrue(response.Success, "Expected the dialog to be opened.");
        Assert.AreEqual("Form/Physical/!Edit", host.Root.ActualRoute.ToPath(), "Expected the dialog over the page, without what the page showed under the other dialog.");
        Assert.AreEqual("Form/Physical/!Edit", host.Root.Journal.Current!.Path, "Expected the history to have it too.");
    }

    [TestMethod]
    public async Task A_dialog_that_replaces_a_dialog_of_a_page_must_fail_when_what_the_page_showed_under_the_dialog_before_cannot_be_emptied()
    {
        using var host = CreateHost();
        host.Plan.ChildNavigatorType = segment => segment.Name switch
        {
            "Form" => typeof(FakeSelectorNavigator),
            "Physical" => typeof(FakeNavigator),
            _ => null
        };
        await ShowPageUnderDialogAsync(host);

        var response = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Physical/!Edit"));

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the move to fail.");
        Assert.AreSequenceEqual(new[] { "The region that shows 'Form/Physical/Owned' cannot be emptied to show 'Form/Physical/!Edit'" }, failed.Errors, "Expected the reason.");
        Assert.IsEmpty(OpenDialogs(host), "Expected no dialog.");
    }

    [TestMethod]
    public async Task A_dialog_that_replaces_a_dialog_of_a_page_that_is_replaced_while_the_page_waits_to_be_emptied_must_not_be_opened()
    {
        using var host = CreateHost();
        await ShowPageUnderDialogAsync(host);
        var queue = new TaskCompletionSource();
        // The emptying of what the page showed under the dialog is the first work of the thread
        host.Services.GetRequiredService<ImmediateDispatcher>().HoldNextAction = queue.Task;
        var moving = host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Physical/!Edit")).AsTask();
        await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Mechanical"));

        queue.SetResult();
        var response = await moving;

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the move whose page was replaced to be given up.");
        Assert.IsEmpty(OpenDialogs(host), "Expected no dialog over the new page.");
        Assert.AreEqual("Form/Mechanical", host.Root.ActualRoute.ToPath(), "Expected the newer page to stay.");
    }

    [TestMethod]
    public async Task A_move_to_a_dialog_of_a_page_must_empty_what_the_selector_shows_again_below_the_page()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Physical/Leased");
        await SelectorOf(host).NavigateRouteAsync(this, "Digital/Website");
        await SelectorOf(host).SelectByUserAsync("Physical");

        var response = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Physical/!Edit"));

        Assert.IsTrue(response.Success, "Expected the dialog to be opened.");
        Assert.AreEqual("Form/Physical/!Edit", host.Root.ActualRoute.ToPath(), "Expected the dialog over the page, without what the page showed when it was hidden.");
    }

    [TestMethod]
    public async Task A_selected_item_whose_page_another_item_replaces_while_the_page_loads_must_not_get_its_default_pages_in_the_region_of_the_new_page()
    {
        using var host = CreateHost();
        host.Plan.ChildNavigatorType = segment => segment.Name switch
        {
            "Form" => typeof(FakeSelectorNavigator),
            "Physical" or "Digital" => typeof(FakeNavigator),
            _ => null
        };
        await host.Root.NavigateRouteAsync(this, "Form/Mechanical");
        var loading = new TaskCompletionSource();
        host.Plan.Loading = segment => segment.Name == "Physical" ? loading.Task : null;
        var selecting = SelectorOf(host).SelectByUserAsync("Physical").AsTask();
        // The newer selection has the region of its page, and its default page is still to be shown
        var domain = new TaskCompletionSource();
        host.Plan.Hold = (_, request) => request.NameSegment.Name == "Domain" ? domain.Task : null;
        var newer = SelectorOf(host).SelectByUserAsync("Digital").AsTask();

        loading.SetResult();
        var response = await selecting.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);
        domain.SetResult();
        var shown = await newer;

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the selection of the page that was replaced to be given up.");
        Assert.DoesNotContain(step => step.Request.NameSegment.Name == "Owned", host.Plan.Navigated, "Expected no default page of the replaced page in the region of the new one.");
        Assert.IsTrue(shown.Success, "Expected the newer selection to show its page.");
        Assert.AreEqual("Form/Digital/Domain", host.Root.ActualRoute.ToPath(), "Expected the page of the newer selection with its default page.");
    }

    [TestMethod]
    public async Task A_route_below_an_item_whose_page_another_item_replaces_while_the_page_loads_must_not_get_the_rest_of_the_route_in_the_region_of_the_new_page()
    {
        using var host = CreateHost();
        host.Plan.ChildNavigatorType = segment => segment.Name switch
        {
            "Form" => typeof(FakeSelectorNavigator),
            "Physical" or "Digital" => typeof(FakeNavigator),
            _ => null
        };
        await host.Root.NavigateRouteAsync(this, "Form/Mechanical");
        var loading = new TaskCompletionSource();
        host.Plan.Loading = segment => segment.Name == "Physical" ? loading.Task : null;
        var navigating = SelectorOf(host).NavigateRouteAsync(this, "Physical/Owned").AsTask();
        // The newer selection has the region of its page, and its default page is still to be shown
        var domain = new TaskCompletionSource();
        host.Plan.Hold = (_, request) => request.NameSegment.Name == "Domain" ? domain.Task : null;
        var newer = SelectorOf(host).SelectByUserAsync("Digital").AsTask();

        loading.SetResult();
        var response = await navigating.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);
        domain.SetResult();
        var shown = await newer;

        var superseded = Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation below the page that was replaced to be given up.");
        Assert.AreEqual("Form/Physical/Owned", superseded.Route.ToPath(), "Expected the route that the navigation asked for.");
        Assert.DoesNotContain(step => step.Request.NameSegment.Name == "Owned", host.Plan.Navigated, "Expected no page of the route in the region of the new page.");
        Assert.IsTrue(shown.Success, "Expected the newer selection to show its page.");
        Assert.AreEqual("Form/Digital/Domain", host.Root.ActualRoute.ToPath(), "Expected the page of the newer selection with its default page.");
    }

    [TestMethod]
    public async Task A_selected_item_whose_page_is_replaced_while_its_region_is_waited_for_must_keep_the_route_that_it_asked_for()
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = segment => segment.Name == "Physical";
        await host.Root.NavigateRouteAsync(this, "Form");
        var pending = SelectorOf(host).SelectByUserAsync("Physical").AsTask();

        await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Login"));
        var response = await pending;

        var superseded = Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected nobody to wait for the region of a page that was left.");
        Assert.AreEqual("Form/Physical/Owned", superseded.Route.ToPath(), "Expected the route from the root that the selection asked for, with the page around the selector.");
    }

    [TestMethod]
    public async Task A_route_with_a_dialog_whose_page_another_item_replaces_while_the_page_loads_must_leave_the_new_page_alone()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Digital/Website");
        await SelectorOf(host).NavigateRouteAsync(this, "Mechanical");
        var loading = new TaskCompletionSource();
        host.Plan.Loading = segment => segment.Name == "Physical" ? loading.Task : null;
        var navigating = SelectorOf(host).NavigateRouteAsync(this, "Physical/!Edit").AsTask();
        // The page of the item is shown again with what it showed when it was hidden
        var newer = await SelectorOf(host).SelectByUserAsync("Digital");

        loading.SetResult();
        var response = await navigating;

        Assert.IsTrue(newer.Success, "Expected the newer selection to show its page.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation whose page was replaced to be given up.");
        Assert.IsEmpty(OpenDialogs(host), "Expected no dialog over the new page.");
        Assert.AreEqual("Form/Digital/Website", host.Root.ActualRoute.ToPath(), "Expected the new page to keep what it shows.");
    }

    [TestMethod]
    public async Task A_route_with_a_dialog_whose_page_the_region_around_it_replaces_while_the_page_loads_must_not_open_the_dialog()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form");
        var loading = new TaskCompletionSource();
        host.Plan.Loading = segment => segment.Name == "Physical" ? loading.Task : null;
        var navigating = SelectorOf(host).NavigateRouteAsync(this, "Physical/!Edit").AsTask();
        var newer = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Login"));

        loading.SetResult();
        var response = await navigating;

        Assert.IsTrue(newer.Success, "Expected the newer page to be shown.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation whose page was replaced to be given up.");
        Assert.IsEmpty(OpenDialogs(host), "Expected no dialog over the new page.");
        Assert.AreEqual("Login", host.Root.ActualRoute.ToPath(), "Expected the newer page to stay.");
    }

    [TestMethod]
    public async Task A_route_with_a_dialog_whose_page_is_replaced_while_what_the_page_showed_waits_to_be_emptied_must_change_nothing()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Physical/Leased");
        await SelectorOf(host).NavigateRouteAsync(this, "Mechanical");
        var dispatcher = host.Services.GetRequiredService<ImmediateDispatcher>();
        var queue = new TaskCompletionSource();
        // The page of Physical is loaded, and the emptying of what it showed is the next work of the thread
        host.Plan.Loading = segment =>
        {
            if (segment.Name == "Physical") dispatcher.HoldNextAction = queue.Task;
            return null;
        };
        var navigating = SelectorOf(host).NavigateRouteAsync(this, "Physical/!Edit").AsTask();
        host.Plan.Loading = null;
        await SelectorOf(host).SelectByUserAsync("Digital");

        queue.SetResult();
        var response = await navigating;
        var shownAfter = host.Root.ActualRoute.ToPath();
        await SelectorOf(host).SelectByUserAsync("Physical");

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation whose page was replaced to be given up.");
        Assert.IsEmpty(OpenDialogs(host), "Expected no dialog over the new page.");
        Assert.AreEqual("Form/Digital/Domain", shownAfter, "Expected the page of the newer selection.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.ActualRoute.ToPath(), "Expected the page that was left to keep what it showed.");
    }

    [TestMethod]
    [DataRow("Form/Physical/Leased", "Form/Mechanical", DisplayName = "a page, and another item is selected")]
    [DataRow("Form/Physical/!Edit", "Form/Mechanical", DisplayName = "a dialog, and another item is selected")]
    [DataRow("Form/Physical/!Edit", "Login", DisplayName = "a dialog, and the region around the selector shows another page")]
    public async Task A_move_below_a_page_that_is_replaced_while_the_rules_of_the_move_are_asked_must_be_given_up(string target, string newer)
    {
        var time = new FakeTimeProvider();
        var rules = new TaskCompletionSource<bool>();
        using var host = CreateHost(time, new GatedAuthorizationService(route => route.ToPath() == target ? rules.Task : null));
        host.Plan.AttachesLate = segment => segment.Name == "Physical";
        await host.Root.NavigateRouteAsync(this, "Form");
        await SelectAsync(SelectorOf(host), "Physical");
        await SelectorOf(host).NavigateRouteAsync(this, "!Note");
        var failures = new List<NavigationFailedResponse>();
        host.Status.NavigationFailed += (_, failed) => failures.Add(failed);
        var moving = host.Root.NavigateToAsync(this, host.Root.ParseRoute(target)).AsTask();
        var shown = await host.Root.NavigateToAsync(this, host.Root.ParseRoute(newer));

        rules.SetResult(true);
        // A move that waits for a region below the newer page ends only after the time of the options
        time.Advance(RegionTimeout);
        var response = await moving;

        Assert.IsTrue(shown.Success, "Expected the newer page to be shown.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the move below the page that was replaced to be given up.");
        Assert.IsEmpty(failures, "Expected no error about a page that was left.");
        Assert.AreEqual(newer, host.Root.ActualRoute.ToPath(), "Expected neither a page nor a dialog of the move over the newer page.");
    }

    [TestMethod]
    public async Task A_move_whose_page_another_item_replaces_while_the_emptying_of_the_page_waits_must_keep_what_the_page_showed()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Physical/Leased");
        await SelectorOf(host).NavigateRouteAsync(this, "Digital/Website");
        var queue = new TaskCompletionSource();
        // The emptying of what the page of the target showed when it was hidden is the first work of the thread
        host.Services.GetRequiredService<ImmediateDispatcher>().HoldNextAction = queue.Task;
        // Without the default item, so that the target ends above the pages of the items
        var moving = host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Physical").Take(2)).AsTask();
        await SelectorOf(host).SelectByUserAsync("Digital");

        queue.SetResult();
        var response = await moving;
        var shownAfter = host.Root.ActualRoute.ToPath();
        await SelectorOf(host).SelectByUserAsync("Physical");

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the move whose page was replaced to be given up.");
        Assert.AreEqual("Form/Digital/Website", shownAfter, "Expected the page of the newer selection.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.ActualRoute.ToPath(), "Expected the page that was left to keep what it showed.");
    }

    [TestMethod]
    public async Task A_move_that_only_closes_a_dialog_must_be_given_up_when_another_item_replaces_the_page_before_the_dialog_closes()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form");
        await SelectAsync(SelectorOf(host), "Physical");
        await SelectorOf(host).NavigateRouteAsync(this, "!Note");
        var dispatcher = host.Services.GetRequiredService<ImmediateDispatcher>();
        var queue = new TaskCompletionSource();
        // The start of the move waits for the thread of the user interface, which is busy
        dispatcher.HasThreadAccess = false;
        dispatcher.HoldNextAction = queue.Task;
        // Without the default item, so that the target ends with the page that the dialog is over, and only the dialog goes
        var moving = host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Physical").Take(2)).AsTask();
        dispatcher.HasThreadAccess = true;

        var newer = await SelectorOf(host).SelectByUserAsync("Digital");
        queue.SetResult();
        var response = await moving.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsTrue(newer.Success, "Expected the newer selection to show its page.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the move whose page was replaced to be given up.");
        Assert.AreEqual("Form/Digital/Domain", host.Root.ActualRoute.ToPath(), "Expected the page of the newer selection.");
    }

    /// <summary>
    /// Opens Form/Report/1/Details and then another item, so that the page of Report is hidden with the pages that it
    /// showed for the value 1.
    /// </summary>
    private static async Task<(NavigationTestHost Host, FakeNavigator Region)> OpenHiddenReport(bool canClear)
    {
        var (host, region) = await OpenReport(canClear);
        await SelectorOf(host).NavigateRouteAsync(typeof(SelectorRegionTests), "Mechanical");
        return (host, region);
    }

    [TestMethod]
    public async Task A_move_to_another_value_of_a_page_that_the_selector_shows_again_must_empty_what_the_page_showed_for_the_value_before()
    {
        var (host, region) = await OpenHiddenReport(canClear: true);
        using var _ = host;

        var response = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Report/2"));

        Assert.IsTrue(response.Success, "Expected the page of the value to be shown.");
        Assert.AreEqual("Form/Report/2", host.Root.ActualRoute.ToPath(), "Expected the page of the value without pages.");
        Assert.AreEqual(1, region.ClearCount, "Expected the region to be emptied before the page is shown for another value.");
        Assert.IsNull(region.NavigatedName, "Expected the page of the value before to be gone from the region.");
    }

    [TestMethod]
    public async Task A_move_to_another_value_of_a_page_that_the_selector_shows_again_must_fail_when_what_the_page_showed_for_the_value_before_cannot_be_emptied()
    {
        var (host, _) = await OpenHiddenReport(canClear: false);
        using var _ = host;

        var response = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Report/2"));

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the move to fail.");
        Assert.AreSequenceEqual(new[] { "The region that shows 'Form/Report/1/Details' cannot be emptied to show 'Form/Report/2'" }, failed.Errors, "Expected the reason.");
        Assert.AreEqual("Form/Mechanical", host.Root.Journal.Current!.Path, "Expected the history to stay.");
    }

    [TestMethod]
    public async Task A_move_to_another_value_of_a_page_that_the_selector_shows_again_must_close_a_dialog_that_the_page_opened_while_it_was_hidden()
    {
        var (host, region) = await OpenHiddenReport(canClear: true);
        using var _ = host;
        await region.NavigateRouteAsync(this, "!Note");
        var dialog = Assert.IsInstanceOfType<FakeDialogNavigator>(region.ChildNavigator, "Expected the dialog over the pages of the hidden page.");

        var response = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Report/2"));

        Assert.IsTrue(response.Success, "Expected the page of the value to be shown.");
        Assert.IsFalse(dialog.IsOpen, "Expected the dialog of the value before not to stay on the screen.");
        Assert.AreEqual(1, region.ClearCount, "Expected the region to be emptied of the page of the value before.");
        Assert.AreEqual("Form/Report/2", host.Root.ActualRoute.ToPath(), "Expected the page of the value without pages.");
    }

    [TestMethod]
    public async Task A_move_that_is_left_while_the_dialog_of_a_hidden_page_closes_must_leave_what_the_page_shows()
    {
        var (host, region) = await OpenHiddenReport(canClear: true);
        using var _ = host;
        await SelectAsync(SelectorOf(host), "Digital");
        await region.NavigateRouteAsync(this, "!Note");
        var closing = new TaskCompletionSource();
        ((FakeDialogNavigator)region.ChildNavigator!).Closing = closing.Task;
        var moving = host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Report/2")).AsTask();
        var isWaiting = !moving.IsCompleted;
        await host.Root.GoBackAsync(this);

        closing.SetResult();
        var response = await moving;

        Assert.IsTrue(isWaiting, "Expected the move to wait until the dialog is closed.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the move to be given up when the user has left.");
        Assert.AreEqual(0, region.ClearCount, "Expected nothing to be emptied for a move that nobody waits for.");
        Assert.AreEqual("Form/Mechanical", host.Root.ActualRoute.ToPath(), "Expected the page that the user went to.");
    }

    [TestMethod]
    public async Task A_page_that_takes_out_a_hidden_page_must_wait_until_the_dialog_of_that_page_is_closed()
    {
        var (host, _, dialog) = await OpenDialogInHiddenPhysicalAsync();
        using var _ = host;
        var closing = new TaskCompletionSource();
        dialog.Closing = closing.Task;

        var opening = host.Root.NavigateRouteAsync(this, "/Login").AsTask();
        var isWaiting = !opening.IsCompleted;
        closing.SetResult();
        var response = await opening;

        Assert.IsTrue(isWaiting, "Expected the page to wait until the dialog is closed.");
        Assert.IsTrue(response.Success, "Expected the page to be shown.");
        Assert.AreEqual("Login", host.Root.ActualRoute.ToPath(), "Expected only the new page in the route.");
    }

    [TestMethod]
    public async Task A_page_must_not_take_out_a_hidden_page_whose_dialog_refuses_to_close()
    {
        var (host, _, dialog) = await OpenDialogInHiddenPhysicalAsync();
        using var _ = host;
        dialog.RefusesToClose = true;

        var response = await host.Root.NavigateRouteAsync(this, "/Login");

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the page not to be shown under the dialog of another page.");
        Assert.AreSequenceEqual(new[] { "The dialog 'Edit' did not close" }, failed.Errors, "Expected the reason.");
        Assert.AreEqual("Form/Mechanical", host.Root.ActualRoute.ToPath(), "Expected the page to stay.");
    }

    [TestMethod]
    public async Task A_dialog_that_opens_while_a_move_that_was_left_closes_the_dialog_of_a_hidden_page_must_stay()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Physical/Leased/!Note");
        await SelectorOf(host).SelectByUserAsync("Mechanical");
        var physical = host.Plan.Alive.Single(navigator => navigator.Region.Segment.Name == "Physical");
        await physical.NavigateRouteAsync(this, "!Edit");
        var edit = Assert.IsInstanceOfType<FakeDialogNavigator>(physical.LeafNavigator, "Expected the dialog over the pages of the hidden page.");
        // Both navigations close the dialog, and going back hears first that it is closed
        var closing = new TaskCompletionSource();
        var closingForBack = new TaskCompletionSource();
        edit.Closing = closing.Task;
        var moving = host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Physical/!Note")).AsTask();
        edit.Closing = closingForBack.Task;
        var goingBack = host.Root.GoBackAsync(this).AsTask();

        closingForBack.SetResult();
        var back = await goingBack;
        var note = Assert.IsInstanceOfType<FakeDialogNavigator>(host.Root.LeafNavigator, "Expected the dialog of the entry.");
        closing.SetResult();
        var response = await moving;

        Assert.IsTrue(back.Success, "Expected going back to show the entry before.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the earlier move to be given up.");
        Assert.IsTrue(note.IsOpen, "Expected the dialog of the entry to stay on the screen.");
        Assert.AreEqual("Form/Physical/Leased/!Note", host.Root.ActualRoute.ToPath(), "Expected the page of the entry with its dialog.");
    }

    [TestMethod]
    public async Task A_move_to_another_value_of_a_page_that_the_selector_shows_again_must_show_the_pages_below_it_anew()
    {
        var (host, region) = await OpenHiddenReport(canClear: true);
        using var _ = host;
        host.Plan.Intercept = SkipShownPage;

        var response = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Report/2/Details"));

        Assert.IsTrue(response.Success, "Expected the page of the value to be shown.");
        Assert.AreEqual("Form/Report/2/Details", host.Root.ActualRoute.ToPath(), "Expected the page below it for the value.");
        Assert.AreEqual(1, region.ClearCount, "Expected the page of the value before not to be taken for the page of the route.");
    }

    [TestMethod]
    [DataRow(true, DisplayName = "a selection of the user")]
    [DataRow(false, DisplayName = "a route")]
    public async Task A_page_without_default_pages_that_another_item_replaces_while_it_loads_must_give_the_navigation_up(bool isSelectedByUser)
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Physical");
        var loading = new TaskCompletionSource();
        host.Plan.Loading = segment => segment.Name == "Mechanical" ? loading.Task : null;
        var selector = SelectorOf(host);
        var navigating = isSelectedByUser
            ? selector.SelectByUserAsync("Mechanical").AsTask()
            : selector.NavigateRouteAsync(this, "Mechanical").AsTask();
        var newer = await selector.SelectByUserAsync("Digital");

        loading.SetResult();
        var response = await navigating;

        Assert.IsTrue(newer.Success, "Expected the newer selection to show its page.");
        var superseded = Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation whose page was replaced to be given up.");
        Assert.AreEqual("Form/Mechanical", superseded.Route.ToPath(), "Expected the route that the navigation asked for.");
        Assert.AreEqual("Form/Digital/Domain", host.Root.ActualRoute.ToPath(), "Expected the page of the newer selection.");
        Assert.AreEqual("Form/Digital/Domain", host.Root.Journal.Current!.Path, "Expected the history to have it.");
    }

    [TestMethod]
    public async Task A_navigation_in_a_page_that_a_dialog_covers_must_show_all_of_its_route_in_the_page()
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = segment => segment.Name == "Physical";
        await host.Root.NavigateRouteAsync(this, "Form");
        await SelectAsync(SelectorOf(host), "Physical");
        await SelectorOf(host).NavigateRouteAsync(this, "!Note");
        // The page attaches its region under the dialog, and its view model goes on there
        var physical = SelectorOf(host).AttachRegion("Physical");

        var response = await physical.NavigateRouteAsync(this, "Leased/Contract");

        Assert.IsTrue(response.Success, "Expected a navigation that is started in a covered page to go on there.");
        Assert.AreEqual("Form/Physical/Leased/Contract", physical.ActualRoute.ToPath(), "Expected the whole route in the page.");
    }

    /// <summary>
    /// Opens Form/Physical with the dialog Note over it, and attaches the region of the covered page, as its view model
    /// can go on there. The regions of the pages of its items come late.
    /// </summary>
    private static async Task<(NavigationTestHost Host, FakeSelectorNavigator Physical)> OpenCoveredPhysical(FakeTimeProvider? time = null, IAuthorizationService? rules = null)
    {
        var host = CreateHost(time, rules);
        host.Plan.AttachesLate = segment => segment.Name is "Physical" or "Leased" or "Rented";
        await host.Root.NavigateRouteAsync(typeof(SelectorRegionTests), "Form");
        await SelectAsync(SelectorOf(host), "Physical");
        await SelectorOf(host).NavigateRouteAsync(typeof(SelectorRegionTests), "!Note");
        return (host, (FakeSelectorNavigator)SelectorOf(host).AttachRegion("Physical"));
    }

    /// <summary>
    /// Goes below an item of the covered page, with a route or with a selection of the item, which shows its default
    /// page.
    /// </summary>
    private static Task<NavigationResponse> GoBelowItemAsync(FakeSelectorNavigator physical, string item, bool isSelectedByUser)
     => isSelectedByUser
        ? physical.SelectByUserAsync(item).AsTask()
        : physical.NavigateRouteAsync(typeof(SelectorRegionTests), item == "Leased" ? "Leased/Contract" : "Rented/Terms").AsTask();

    [TestMethod]
    [DataRow("Leased", "Form/Physical/Leased/Contract", false, DisplayName = "a route")]
    [DataRow("Rented", "Form/Physical/Rented/Terms", true, DisplayName = "a selection of an item with a default page")]
    public async Task A_navigation_in_a_page_that_a_dialog_covers_must_wait_for_a_region_that_comes_late(
        string item,
        string shown,
        bool isSelectedByUser
    )
    {
        var (host, physical) = await OpenCoveredPhysical();
        using var _ = host;

        var pending = GoBelowItemAsync(physical, item, isSelectedByUser);
        var isWaiting = !pending.IsCompleted;
        physical.AttachRegion(item);
        var response = await pending;

        Assert.IsTrue(isWaiting, "Expected the navigation to wait for the region.");
        Assert.IsTrue(response.Success, "Expected a navigation that is started in a covered page to go on there.");
        Assert.AreEqual(shown, physical.ActualRoute.ToPath(), "Expected the whole route in the page.");
    }

    [TestMethod]
    [DataRow("Leased", "Contract", false, DisplayName = "a route")]
    [DataRow("Rented", "Terms", true, DisplayName = "a selection of an item with a default page")]
    public async Task A_navigation_in_a_page_that_a_dialog_covers_must_fail_when_its_region_does_not_come_in_time(
        string item,
        string next,
        bool isSelectedByUser
    )
    {
        var time = new FakeTimeProvider();
        var (host, physical) = await OpenCoveredPhysical(time);
        using var _ = host;
        var failures = new List<NavigationFailedResponse>();
        host.Status.NavigationFailed += (_, failed) => failures.Add(failed);

        var pending = GoBelowItemAsync(physical, item, isSelectedByUser);
        time.Advance(RegionTimeout);
        var response = await pending;

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected a page without a region to fail the navigation.");
        Assert.AreSequenceEqual(new[] { $"The page 'Form/Physical/{item}' has no region to show '{next}'" }, failed.Errors, "Expected the reason.");
        Assert.HasCount(1, failures, "Expected the failure to be announced.");
    }

    [TestMethod]
    public async Task A_navigation_in_a_page_that_a_dialog_covers_whose_page_is_replaced_while_its_region_is_waited_for_must_be_given_up()
    {
        var (host, physical) = await OpenCoveredPhysical();
        using var _ = host;
        var pending = GoBelowItemAsync(physical, "Leased", isSelectedByUser: false);

        var newer = await physical.NavigateRouteAsync(this, "Owned");
        var response = await pending.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsTrue(newer.Success, "Expected the newer page to be shown.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected nobody to wait for the region of a page that was left.");
    }

    [TestMethod]
    public async Task A_navigation_whose_page_an_outer_selector_hides_while_the_start_is_announced_must_be_given_up()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Physical/Leased");
        // The region inside the page of Leased, which two regions are around: the one of Physical, which does not change
        // when the selector of Form hides the page of Physical, and the selector itself
        var leased = (FakeSelectorNavigator)SelectorOf(host).ChildNavigator!.ChildNavigator!;
        var dispatcher = host.Services.GetRequiredService<ImmediateDispatcher>();
        var queue = new TaskCompletionSource();
        // The start of the navigation is announced on the thread of the user interface, which is busy
        dispatcher.HasThreadAccess = false;
        dispatcher.HoldNextAction = queue.Task;
        var navigating = leased.NavigateRouteAsync(this, "Contract").AsTask();
        dispatcher.HasThreadAccess = true;

        var newer = await SelectorOf(host).SelectByUserAsync("Digital");
        queue.SetResult();
        var response = await navigating.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsTrue(newer.Success, "Expected the newer selection to show its page.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation that was started on the screen to be given up when its page is hidden.");
        Assert.AreEqual(string.Empty, leased.Selected, "Expected the hidden page to show nothing new.");
        Assert.AreEqual("Form/Digital/Domain", host.Root.ActualRoute.ToPath(), "Expected the page of the newer selection.");
    }

    [TestMethod]
    [DataRow("Physical/!Edit", "!Edit", DisplayName = "a dialog")]
    [DataRow("Physical/Leased", "Leased", DisplayName = "a page")]
    public async Task A_step_below_a_page_that_another_item_replaces_while_the_rules_of_the_step_are_asked_must_be_given_up(string route, string last)
    {
        var rules = new TaskCompletionSource<bool>();
        var isHeld = false;
        using var host = CreateHost(rules: new GatedAuthorizationService(asked => isHeld && asked.ToPath().EndsWith(last) ? rules.Task : null));
        await host.Root.NavigateRouteAsync(this, "Form/Mechanical");
        // The rules of the page are asked before it is shown, and those of the step below it after it has loaded
        host.Plan.Loading = segment =>
        {
            isHeld |= segment.Name == "Physical";
            return null;
        };
        var failures = new List<NavigationFailedResponse>();
        host.Status.NavigationFailed += (_, failed) => failures.Add(failed);
        var navigating = SelectorOf(host).NavigateRouteAsync(this, route).AsTask();
        var physical = (FakeSelectorNavigator)SelectorOf(host).ChildNavigator!;
        var newer = await SelectorOf(host).SelectByUserAsync("Digital");

        rules.SetResult(true);
        var response = await navigating;

        Assert.IsTrue(newer.Success, "Expected the newer selection to show its page.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the step below the page that was replaced to be given up.");
        Assert.IsEmpty(failures, "Expected no error about a page that was left.");
        Assert.AreEqual(string.Empty, physical.Selected, "Expected the page that was left to show nothing new.");
        Assert.IsNotInstanceOfType<IDialogNavigator>(physical.LeafNavigator, "Expected no dialog over the new page.");
        Assert.AreEqual("Form/Digital/Domain", host.Root.ActualRoute.ToPath(), "Expected the page of the newer selection.");
    }

    [TestMethod]
    [DataRow("!Edit", DisplayName = "a dialog")]
    [DataRow("Leased", DisplayName = "a page")]
    public async Task A_navigation_in_a_page_that_another_item_replaces_while_its_rules_are_asked_must_be_given_up(string route)
    {
        var rules = new TaskCompletionSource<bool>();
        var isHeld = false;
        using var host = CreateHost(rules: new GatedAuthorizationService(asked => isHeld && asked.ToPath().EndsWith(route) ? rules.Task : null));
        await host.Root.NavigateRouteAsync(this, "Form/Physical");
        var physical = (FakeSelectorNavigator)SelectorOf(host).ChildNavigator!;
        isHeld = true;
        var navigating = physical.NavigateRouteAsync(this, route).AsTask();
        var newer = await SelectorOf(host).SelectByUserAsync("Digital");

        rules.SetResult(true);
        var response = await navigating;

        Assert.IsTrue(newer.Success, "Expected the newer selection to show its page.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation in the page that was replaced to be given up.");
        Assert.AreEqual("Owned", physical.Selected, "Expected the page that was left to keep what it showed.");
        Assert.IsNotInstanceOfType<IDialogNavigator>(physical.LeafNavigator, "Expected no dialog over the new page.");
        Assert.AreEqual("Form/Digital/Domain", host.Root.ActualRoute.ToPath(), "Expected the page of the newer selection.");
    }

    [TestMethod]
    [DataRow("Form/Report/1", DisplayName = "a region that shows nothing yet")]
    [DataRow("Form/Report/1/Details", DisplayName = "a region that is emptied for the new value")]
    public async Task A_navigation_in_a_page_that_gets_another_value_while_its_rules_are_asked_must_be_given_up(string shown)
    {
        var rules = new TaskCompletionSource<bool>();
        var isHeld = false;
        using var host = CreateHost(rules: new GatedAuthorizationService(asked => isHeld && asked.ToPath().EndsWith("Details") ? rules.Task : null));
        host.Plan.ChildNavigatorType = segment => segment.Name switch
        {
            "Form" => typeof(FakeSelectorNavigator),
            "Report" => typeof(FakeNavigator),
            _ => null
        };
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, shown);
        var region = (FakeNavigator)SelectorOf(host).ChildNavigator!;
        isHeld = true;
        var navigating = region.NavigateRouteAsync(this, "Details").AsTask();
        var newer = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Report/2"));

        rules.SetResult(true);
        var response = await navigating;

        Assert.IsTrue(newer.Success, "Expected the page of the new value to be shown.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation in the page of the value before to be given up.");
        Assert.IsNull(region.NavigatedName, "Expected no page of the value before to be created in the region.");
        Assert.AreEqual("Form/Report/2", SelectorOf(host).Route.ToPath(), "Expected the page of the new value to stay.");
    }

    [TestMethod]
    [DataRow("./Details", "Details", DisplayName = "a page in the region of the page")]
    [DataRow("!Note", "!Note", DisplayName = "a dialog over the page")]
    public async Task A_navigation_from_a_page_must_be_given_up_when_the_page_gets_another_value_and_the_first_one_again_while_its_rules_are_asked(
        string route,
        string last
    )
    {
        var rules = new TaskCompletionSource<bool>();
        using var host = CreateHost(rules: new GatedAuthorizationService(asked => asked.ToPath().EndsWith(last) ? rules.Task : null));
        host.Plan.ChildNavigatorType = segment => segment.Name switch
        {
            "Form" => typeof(FakeSelectorNavigator),
            "Report" => typeof(FakeNavigator),
            _ => null
        };
        await host.Root.NavigateRouteAsync(this, "Form/Report/1");
        var navigating = SelectorOf(host).NavigateRouteAsync(this, route).AsTask();
        var isWaiting = !navigating.IsCompleted;
        await SelectorOf(host).NavigateRouteAsync(this, "Report/2");
        await SelectorOf(host).NavigateRouteAsync(this, "Report/1");

        rules.SetResult(true);
        var response = await navigating;

        Assert.IsTrue(isWaiting, "Expected the navigation to wait for the rules.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation of the page that was left to be given up.");
        Assert.AreEqual("Form/Report/1", host.Root.ActualRoute.ToPath(), "Expected the page as the newest navigation shows it.");
        Assert.IsEmpty(OpenDialogs(host), "Expected no dialog.");
    }

    [TestMethod]
    public async Task A_dialog_of_a_page_without_a_value_must_be_given_up_when_the_page_gets_one_while_its_rules_are_asked()
    {
        var rules = new TaskCompletionSource<bool>();
        var isHeld = false;
        using var host = CreateHost(
            rules: new GatedAuthorizationService(asked => isHeld && asked.ToPath().EndsWith("!Note") ? rules.Task : null),
            isReportValueOptional: true
        );
        await host.Root.NavigateRouteAsync(this, "Form/Report");
        isHeld = true;
        var opening = SelectorOf(host).NavigateRouteAsync(this, "!Note").AsTask();
        var newer = await SelectorOf(host).NavigateRouteAsync(this, "Report/2");

        rules.SetResult(true);
        var response = await opening;

        Assert.IsTrue(newer.Success, "Expected the page of the value to be shown.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the dialog of the page without the value to be given up.");
        Assert.AreEqual("Form/Report/2", host.Root.ActualRoute.ToPath(), "Expected no dialog over the page of the value.");
    }

    /// <summary>
    /// Creates a host in which the page of Report has a region of its own, and whose rules hold back one of the asks about
    /// the dialog Note. They are asked twice: before the dialog is created, and right before it is opened.
    /// </summary>
    /// <param name="heldAsk">The number of the ask that is held back.</param>
    /// <param name="answer">The answer to it.</param>
    /// <param name="values">Gets the value of the report that every ask was about.</param>
    private static NavigationTestHost CreateHostWithHeldNote(int heldAsk, Task<bool> answer, List<object?> values)
    {
        var host = CreateHost(rules: new GatedAuthorizationService(asked =>
        {
            if (!asked.ToPath().EndsWith("!Note")) return null;

            values.Add(asked.Data.GetValueOrDefault("ReportId"));
            return values.Count == heldAsk ? answer : null;
        }));
        host.Plan.ChildNavigatorType = segment => segment.Name switch
        {
            "Form" or "Physical" => typeof(FakeSelectorNavigator),
            "Report" => typeof(FakeNavigator),
            _ => null
        };
        return host;
    }

    [TestMethod]
    [DataRow(1, DisplayName = "before the dialog is created")]
    [DataRow(2, DisplayName = "right before the dialog is opened")]
    public async Task A_dialog_must_get_the_value_of_the_page_that_is_shown_under_it_while_its_rules_are_asked(int heldAsk)
    {
        var rules = new TaskCompletionSource<bool>();
        var values = new List<object?>();
        using var host = CreateHostWithHeldNote(heldAsk, rules.Task, values);
        object? given = null;
        host.Plan.DialogContent = request => given = request.Route.Data.GetValueOrDefault("ReportId");
        await host.Root.NavigateRouteAsync(this, "Form/Report/1");
        // Through the root, so over whatever is shown
        var opening = host.Root.NavigateRouteAsync(this, "!Note").AsTask();
        var isWaiting = !opening.IsCompleted;
        var newer = await SelectorOf(host).NavigateRouteAsync(this, "Report/2");

        rules.SetResult(true);
        var response = await opening;

        Assert.IsTrue(isWaiting && newer.Success, "Expected the page to get the value while the dialog waits for the rules.");
        Assert.IsTrue(response.Success, "Expected the dialog to be opened over what is shown.");
        Assert.AreSequenceEqual(new[] { "Note" }, OpenDialogs(host), "Expected the dialog once.");
        Assert.AreEqual("Form/Report/2/!Note", host.Root.ActualRoute.ToPath(), "Expected the dialog in the route of the page.");
        Assert.AreEqual("2", given, "Expected the dialog to get the value of the page that it is over.");
        Assert.AreEqual("2", host.Root.ActualRoute.Data["ReportId"], "Expected the route to have that value.");
        Assert.AreEqual("2", values[^1], "Expected the rules to be asked about what the dialog gets.");
    }

    [TestMethod]
    [DataRow("Form/Physical/Leased", "Form/Physical/Owned", DisplayName = "a page inside the page of the item")]
    [DataRow("Form/Physical/Owned", "Form/Mechanical", DisplayName = "the page of the item")]
    public async Task A_dialog_must_be_opened_over_the_page_that_is_shown_right_before_it_is_opened(string shown, string newer)
    {
        var rules = new TaskCompletionSource<bool>();
        using var host = CreateHostWithHeldNote(heldAsk: 2, rules.Task, []);
        await host.Root.NavigateRouteAsync(this, shown);
        var opening = host.Root.NavigateRouteAsync(this, "!Note").AsTask();
        var isWaiting = !opening.IsCompleted;
        var selected = newer.EndsWith("Owned")
            ? await ((FakeSelectorNavigator)SelectorOf(host).ChildNavigator!).SelectByUserAsync("Owned")
            : await SelectorOf(host).SelectByUserAsync("Mechanical");

        rules.SetResult(true);
        var response = await opening;

        Assert.IsTrue(isWaiting && selected.Success, "Expected the page to be shown while the dialog waits for the rules.");
        Assert.IsTrue(response.Success, "Expected the dialog to be opened over what is shown.");
        Assert.AreSequenceEqual(new[] { "Note" }, OpenDialogs(host), "Expected the dialog once.");
        Assert.AreEqual($"{newer}/!Note", host.Root.ActualRoute.ToPath(), "Expected the dialog that is open to be in the route.");
        Assert.AreEqual($"{newer}/!Note", host.Root.Journal.Current!.Path, "Expected the history to have it.");
    }

    [TestMethod]
    [DataRow(1, DisplayName = "before the dialog is created")]
    [DataRow(2, DisplayName = "right before the dialog is opened")]
    public async Task A_dialog_that_the_rules_refuse_must_not_be_opened_over_a_page_that_is_shown_meanwhile(int heldAsk)
    {
        var rules = new TaskCompletionSource<bool>();
        var values = new List<object?>();
        using var host = CreateHostWithHeldNote(heldAsk, rules.Task, values);
        await host.Root.NavigateRouteAsync(this, "Form/Report/1");
        var opening = host.Root.NavigateRouteAsync(this, "!Note").AsTask();
        await SelectorOf(host).NavigateRouteAsync(this, "Report/2");

        rules.SetResult(false);
        var response = await opening;

        Assert.IsInstanceOfType<NavigationDeniedResponse>(response, "Expected the refusal to end the request.");
        Assert.HasCount(heldAsk, values, "Expected the rules not to be asked again.");
        Assert.IsEmpty(OpenDialogs(host), "Expected no dialog.");
        Assert.AreEqual("Form/Report/2", host.Root.ActualRoute.ToPath(), "Expected the newer page to stay.");
    }

    [TestMethod]
    public async Task A_dialog_must_not_be_opened_over_a_page_whose_value_its_rules_refuse()
    {
        var rules = new TaskCompletionSource<bool>();
        var asks = 0;
        using var host = CreateHost(rules: new GatedAuthorizationService(asked =>
            !asked.ToPath().EndsWith("!Note") ? null
            : ++asks == 1 ? rules.Task
            : Task.FromResult("1".Equals(asked.Data.GetValueOrDefault("ReportId")))));
        await host.Root.NavigateRouteAsync(this, "Form/Report/1");
        var opening = host.Root.NavigateRouteAsync(this, "!Note").AsTask();
        await SelectorOf(host).NavigateRouteAsync(this, "Report/2");

        rules.SetResult(true);
        var response = await opening;

        Assert.IsInstanceOfType<NavigationDeniedResponse>(response, "Expected the rules to refuse the dialog of the newer page.");
        Assert.IsEmpty(OpenDialogs(host), "Expected no dialog.");
        Assert.AreEqual("Form/Report/2", host.Root.ActualRoute.WithoutDialog().ToPath(), "Expected the newer page to stay.");
    }

    [TestMethod]
    [DataRow(true, "Edit", DisplayName = "a move to a dialog of the page")]
    [DataRow(false, "Note", DisplayName = "a dialog that is requested through the selector")]
    public async Task A_dialog_whose_page_another_item_replaces_while_the_rules_of_the_dialog_are_asked_must_not_be_opened(
        bool isMove,
        string dialog
    )
    {
        var rules = new TaskCompletionSource<bool>();
        using var host = CreateHost(rules: new GatedAuthorizationService(asked => asked.ToPath().EndsWith($"!{dialog}") ? rules.Task : null));
        host.Plan.AttachesLate = segment => segment.Name == "Physical";
        await host.Root.NavigateRouteAsync(this, "Form");
        await SelectAsync(SelectorOf(host), "Physical");
        var opening = isMove
            ? host.Root.NavigateToAsync(this, host.Root.ParseRoute($"Form/Physical/!{dialog}")).AsTask()
            : SelectorOf(host).NavigateRouteAsync(this, $"!{dialog}").AsTask();
        var newer = await SelectorOf(host).SelectByUserAsync("Mechanical");

        rules.SetResult(true);
        var response = await opening;

        Assert.IsTrue(newer.Success, "Expected the newer selection to show its page.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the dialog of the page that was replaced to be given up.");
        Assert.IsEmpty(OpenDialogs(host), "Expected no dialog over the new page.");
        Assert.AreEqual("Form/Mechanical", host.Root.ActualRoute.ToPath(), "Expected the page of the newer selection.");
        Assert.AreEqual("Form/Mechanical", host.Root.Journal.Current!.Path, "Expected the history to have it.");
    }

    [TestMethod]
    public async Task A_page_that_another_item_replaces_while_the_step_below_it_waits_for_the_thread_must_not_get_the_step()
    {
        var queue = new TaskCompletionSource();
        var isHeld = false;
        ImmediateDispatcher? dispatcher = null;
        // The rules allow the step at once, and the creation of its page then waits for the thread of the user interface
        using var host = CreateHost(rules: new GatedAuthorizationService(asked =>
        {
            if (isHeld && asked.ToPath().EndsWith("Leased"))
            {
                isHeld = false;
                dispatcher!.HasThreadAccess = false;
                dispatcher.HoldNextAction = queue.Task;
            }

            return null;
        }));
        dispatcher = host.Services.GetRequiredService<ImmediateDispatcher>();
        await host.Root.NavigateRouteAsync(this, "Form/Mechanical");
        host.Plan.Loading = segment =>
        {
            isHeld |= segment.Name == "Physical";
            return null;
        };
        var navigating = SelectorOf(host).NavigateRouteAsync(this, "Physical/Leased").AsTask();
        var physical = (FakeSelectorNavigator)SelectorOf(host).ChildNavigator!;
        await SelectorOf(host).SelectByUserAsync("Digital");

        dispatcher.HasThreadAccess = true;
        queue.SetResult();
        var response = await navigating;

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the step below the page that was replaced to be given up.");
        Assert.AreEqual(string.Empty, physical.Selected, "Expected the page that was left to show nothing new.");
        Assert.AreEqual("Form/Digital/Domain", host.Root.ActualRoute.ToPath(), "Expected the page of the newer selection.");
    }

    /// <summary>
    /// Leaves the page of Physical and goes back to it. The selector shows it again with the region that it had, so only
    /// the number of the page tells that the user was away.
    /// </summary>
    private static async Task LeavePhysicalAndReturnAsync(NavigationTestHost host)
    {
        await SelectorOf(host).SelectByUserAsync("Digital");
        await SelectorOf(host).SelectByUserAsync("Physical");
    }

    [TestMethod]
    [DataRow("Leased/Contract", DisplayName = "the route goes on below the page that loads")]
    [DataRow("Leased", DisplayName = "the route ends with the page that loads")]
    public async Task A_route_in_a_page_that_is_left_and_selected_again_while_its_first_page_loads_must_be_given_up(string route)
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Physical");
        var loading = new TaskCompletionSource();
        host.Plan.Loading = segment => segment.Name == "Leased" ? loading.Task : null;
        var navigating = SelectorOf(host).ChildNavigator!.NavigateRouteAsync(this, route).AsTask();
        await LeavePhysicalAndReturnAsync(host);

        loading.SetResult();
        var response = await navigating.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the route to be given up when the user left its page, also when the page is shown again.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.ActualRoute.ToPath(), "Expected what the newer selection showed.");
    }

    [TestMethod]
    [DataRow("Form/Physical", "Leased/Contract", false, DisplayName = "the second page of a route")]
    [DataRow("Form/Physical/Leased", "Contract", false, DisplayName = "a page inside another page of the selector")]
    [DataRow("Form/Physical/Leased", "Form/Physical/Leased/Contract", true, DisplayName = "a move below such a page")]
    public async Task A_navigation_below_a_page_that_is_left_and_selected_again_while_the_rules_of_its_step_are_asked_must_be_given_up(
        string shown,
        string route,
        bool isMove
    )
    {
        var rules = new TaskCompletionSource<bool>();
        var isHeld = false;
        using var host = CreateHost(rules: new GatedAuthorizationService(asked => isHeld && asked.Segments[^1].Segment.Name == "Contract" ? rules.Task : null));
        await host.Root.NavigateRouteAsync(this, shown);
        var around = shown == "Form/Physical" ? SelectorOf(host).ChildNavigator! : host.Root.LeafNavigator;
        // The rules of a step are asked about the whole route that it is a part of, so the first step is allowed before that
        host.Plan.Loading = segment =>
        {
            isHeld |= segment.Name == "Leased";
            return null;
        };
        isHeld = shown != "Form/Physical";
        var navigating = isMove
            ? host.Root.NavigateToAsync(this, host.Root.ParseRoute(route)).AsTask()
            : around.NavigateRouteAsync(this, route).AsTask();
        Assert.IsFalse(navigating.IsCompleted, "Expected the navigation to wait for the rules.");
        await LeavePhysicalAndReturnAsync(host);

        rules.SetResult(true);
        var response = await navigating.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation to be given up when the user left its page, also when the page is shown again.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.ActualRoute.ToPath(), "Expected no page that the user did not ask for after the return.");
    }

    /// <summary>
    /// Opens Form/Physical/Leased and then the item Mechanical, so that the page of Physical is hidden.
    /// </summary>
    /// <returns>The host and the region inside the hidden page.</returns>
    private static async Task<(NavigationTestHost Host, FakeSelectorNavigator Physical)> OpenHiddenPhysicalAsync(IAuthorizationService? rules = null)
    {
        var host = CreateHost(rules: rules);
        await host.Root.NavigateRouteAsync(typeof(SelectorRegionTests), "Form/Physical/Leased");
        var physical = (FakeSelectorNavigator)SelectorOf(host).ChildNavigator!;
        await SelectorOf(host).SelectByUserAsync("Mechanical");
        return (host, physical);
    }

    [TestMethod]
    [DataRow(false, DisplayName = "a route")]
    [DataRow(true, DisplayName = "a selection of an item with a default page")]
    public async Task A_navigation_that_is_started_in_a_hidden_page_must_go_on_there(bool isSelectedByUser)
    {
        var (host, physical) = await OpenHiddenPhysicalAsync();
        using var _ = host;

        var response = await GoBelowItemAsync(physical, "Rented", isSelectedByUser);
        var shown = host.Root.ActualRoute.ToPath();
        var recorded = Paths(host);
        await SelectorOf(host).SelectByUserAsync("Physical");

        Assert.IsTrue(response.Success, "Expected a navigation that is started in a hidden page to go on there.");
        Assert.AreEqual("Form/Physical/Rented/Terms", response.Route.ToPath(), "Expected the response to name the hidden page.");
        Assert.AreEqual("Form/Mechanical", shown, "Expected the page on the screen to stay.");
        Assert.AreSequenceEqual(new[] { "Form/Physical/Leased", "Form/Mechanical" }, recorded, "Expected no entry for what the user does not see.");
        Assert.AreEqual("Form/Physical/Rented/Terms", host.Root.ActualRoute.ToPath(), "Expected the hidden page to show it when the user selects the page.");
    }

    [TestMethod]
    [DataRow("Digital", "Form/Digital/Domain", DisplayName = "another item")]
    [DataRow("Physical", "Form/Physical/Leased/Contract", DisplayName = "the item of the page")]
    public async Task A_navigation_that_is_started_in_a_hidden_page_must_go_on_there_when_the_user_selects_an_item_meanwhile(string item, string shown)
    {
        var rules = new TaskCompletionSource<bool>();
        var (host, physical) = await OpenHiddenPhysicalAsync(new GatedAuthorizationService(asked => asked.ToPath().EndsWith("Contract") ? rules.Task : null));
        using var _ = host;
        var navigating = physical.ChildNavigator!.NavigateRouteAsync(this, "Contract").AsTask();
        var isWaiting = !navigating.IsCompleted;
        await SelectorOf(host).SelectByUserAsync(item);

        rules.SetResult(true);
        var response = await navigating;

        Assert.IsTrue(isWaiting, "Expected the navigation to wait for its rules.");
        Assert.IsTrue(response.Success, "Expected a selector that hides or shows the page not to replace it.");
        Assert.AreEqual("Form/Physical/Leased/Contract", physical.ActualRoute.ToPath(), "Expected the page to be shown inside the hidden page.");
        Assert.AreEqual(shown, host.Root.ActualRoute.ToPath(), "Expected the page that the user selected.");
    }

    [TestMethod]
    [DataRow("Digital", "Form/Digital/Domain", DisplayName = "another item")]
    [DataRow("Physical", "Form/Physical/Owned", DisplayName = "the item of the page")]
    public async Task A_navigation_that_is_started_directly_below_a_hidden_page_must_go_on_there_when_the_user_selects_an_item_meanwhile(string item, string shown)
    {
        var rules = new TaskCompletionSource<bool>();
        var (host, physical) = await OpenHiddenPhysicalAsync(new GatedAuthorizationService(asked => asked.ToPath().EndsWith("Owned") ? rules.Task : null));
        using var _ = host;
        var navigating = physical.NavigateRouteAsync(this, "Owned").AsTask();
        await SelectorOf(host).SelectByUserAsync(item);

        rules.SetResult(true);
        var response = await navigating;

        Assert.IsTrue(response.Success, "Expected a selector that shows one more item, or the page again, not to replace the hidden page.");
        Assert.AreEqual("Form/Physical/Owned", physical.ActualRoute.ToPath(), "Expected the page to be shown inside the hidden page.");
        Assert.AreEqual(shown, host.Root.ActualRoute.ToPath(), "Expected the page that the user selected.");
    }

    [TestMethod]
    public async Task A_navigation_that_is_started_in_a_page_that_was_not_shown_yet_must_go_on_there_when_the_user_selects_the_page_meanwhile()
    {
        var rules = new TaskCompletionSource<bool>();
        using var host = CreateHost(rules: new GatedAuthorizationService(asked => asked.ToPath().EndsWith("Leased") ? rules.Task : null));
        await host.Root.NavigateRouteAsync(this, "Form/Mechanical");
        var physical = SelectorOf(host).AttachRegion("Physical");
        var navigating = physical.NavigateRouteAsync(this, "Leased").AsTask();
        await SelectorOf(host).SelectByUserAsync("Physical");

        rules.SetResult(true);
        var response = await navigating;

        Assert.IsTrue(response.Success, "Expected the first showing of the page not to replace it.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.ActualRoute.ToPath(), "Expected the page to be shown inside the page that the user selected.");
    }

    [TestMethod]
    [DataRow("Form/Report/2", "Form/Report/2", DisplayName = "the page gets another value")]
    [DataRow("Login", "Login", DisplayName = "the page around the selector is replaced")]
    public async Task A_navigation_that_is_started_in_a_hidden_page_must_be_given_up_when_the_page_is_replaced_meanwhile(string newer, string shown)
    {
        var rules = new TaskCompletionSource<bool>();
        var isHeld = false;
        using var host = CreateHost(rules: new GatedAuthorizationService(asked => isHeld && asked.ToPath().EndsWith("Details") ? rules.Task : null));
        host.Plan.ChildNavigatorType = segment => segment.Name switch
        {
            "Form" => typeof(FakeSelectorNavigator),
            "Report" => typeof(FakeNavigator),
            _ => null
        };
        await host.Root.NavigateRouteAsync(this, "Form/Report/1");
        var region = (FakeNavigator)SelectorOf(host).ChildNavigator!;
        await SelectorOf(host).SelectByUserAsync("Mechanical");
        isHeld = true;
        var navigating = region.NavigateRouteAsync(this, "Details").AsTask();
        await host.Root.NavigateToAsync(this, host.Root.ParseRoute(newer));

        rules.SetResult(true);
        var response = await navigating;

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation in the page that was replaced to be given up.");
        Assert.IsNull(region.NavigatedName, "Expected no page of the value before to be created in the region.");
        Assert.AreEqual(shown, host.Root.ActualRoute.ToPath(), "Expected the newer page.");
    }

    [TestMethod]
    [DataRow(false, "Login", "Login", DisplayName = "a route, when another page is shown")]
    [DataRow(false, "Form/Digital", "Form/Digital/Domain", DisplayName = "a route, when the page around is created again")]
    [DataRow(true, "Login", "Login", DisplayName = "a dialog, when another page is shown")]
    [DataRow(true, "Form/Digital", "Form/Digital/Domain", DisplayName = "a dialog, when the page around is created again")]
    public async Task A_navigation_that_is_started_inside_a_hidden_page_must_be_given_up_when_the_page_around_is_replaced_meanwhile(
        bool isDialog,
        string newer,
        string shown
    )
    {
        var rules = new TaskCompletionSource<bool>();
        var (host, physical) = await OpenHiddenPhysicalAsync(new GatedAuthorizationService(
            asked => asked.Segments[^1].Segment.Name is "Contract" or "Edit" ? rules.Task : null));
        using var _ = host;
        var navigating = (isDialog
            ? physical.NavigateRouteAsync(this, "!Edit")
            : physical.ChildNavigator!.NavigateRouteAsync(this, "Contract")).AsTask();
        var isWaiting = !navigating.IsCompleted;
        await host.Root.NavigateRouteAsync(this, newer);

        rules.SetResult(true);
        var response = await navigating;

        Assert.IsTrue(isWaiting, "Expected the navigation to wait for its rules.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation in a page that is gone to be given up.");
        Assert.AreEqual("Form/Physical/Leased", physical.ActualRoute.ToPath(), "Expected nothing new in the page that is gone.");
        Assert.IsEmpty(OpenDialogs(host), "Expected no dialog over the newer page.");
        Assert.AreEqual(shown, host.Root.ActualRoute.ToPath(), "Expected the newer page.");
    }

    /// <summary>
    /// Opens the dialog Settings over the page Form. The region of the dialog is a selector with the items General, which
    /// shows the page Language in its region, and Advanced.
    /// </summary>
    /// <param name="isGeneralHidden">Whether Advanced is selected, so that the page of General is hidden.</param>
    /// <param name="rules">The rules, or <see langword="null"/> for an answer at once.</param>
    /// <returns>The host, the dialog and the region inside the page of General.</returns>
    private static async Task<(NavigationTestHost Host, FakeDialogNavigator Dialog, FakeSelectorNavigator General)> OpenSettingsAsync(
        bool isGeneralHidden,
        IAuthorizationService? rules = null
    )
    {
        var host = NavigationTestHost.Create(
            (views, _, routes) =>
            {
                views.Register(new ViewMap<PageView>());
                routes.Register((v, _) => [
                    new NameSegment("Form", v[typeof(PageView)], nested: [
                        new DialogSegment("Settings", v[typeof(PageView)], nested: [
                            new NameSegment("General", nested: [
                                new NameSegment("Language"),
                                new NameSegment("Currency", nested: [new NameSegment("Symbol")])
                            ]),
                            new NameSegment("Advanced")
                        ])
                    ])
                ]);
            },
            services =>
            {
                services.AddSingleton<TimeProvider>(new FakeTimeProvider());
                if (rules is not null) services.RemoveAll<IAuthorizationService>().AddSingleton(rules);
            }
        );
        host.Plan.ChildNavigatorType = segment => segment.Name is "Settings" or "General" or "Currency" ? typeof(FakeSelectorNavigator) : null;
        await host.Root.NavigateRouteAsync(typeof(SelectorRegionTests), "Form/!Settings/General/Language");
        var dialog = (FakeDialogNavigator)host.Root.ChildNavigator!;
        var items = (FakeSelectorNavigator)dialog.ChildNavigator!;
        var general = (FakeSelectorNavigator)items.ChildNavigator!;
        if (isGeneralHidden) await items.SelectByUserAsync("Advanced");
        return (host, dialog, general);
    }

    [TestMethod]
    [DataRow(false, false, DisplayName = "by the user")]
    [DataRow(false, true, DisplayName = "by the user, and opens again")]
    [DataRow(true, false, DisplayName = "by a move to its page")]
    public async Task A_navigation_that_is_started_in_a_hidden_page_of_a_dialog_must_be_given_up_when_the_dialog_is_closed_meanwhile(bool isClosedByMove, bool isOpenedAgain)
    {
        var rules = new TaskCompletionSource<bool>();
        var (host, dialog, general) = await OpenSettingsAsync(
            isGeneralHidden: true,
            new GatedAuthorizationService(asked => asked.ToPath().EndsWith("Currency") ? rules.Task : null)
        );
        using var _ = host;
        var navigating = general.NavigateRouteAsync(this, "Currency").AsTask();
        var isWaiting = !navigating.IsCompleted;
        if (isClosedByMove) await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form"));
        else dialog.CloseByUser();
        if (isOpenedAgain) await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/!Settings/Advanced"));
        var shown = host.Root.ActualRoute.ToPath();

        rules.SetResult(true);
        var response = await navigating;

        Assert.IsTrue(isWaiting, "Expected the navigation to wait for its rules.");
        Assert.IsFalse(dialog.IsOpen, "Expected the dialog to be closed.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation in a dialog that is gone to be given up.");
        Assert.AreEqual("Language", general.Selected, "Expected nothing new in the dialog that is gone.");
        Assert.AreEqual(isOpenedAgain ? "Form/!Settings/Advanced" : "Form", shown, "Expected what is shown without that dialog.");
        Assert.AreEqual(shown, host.Root.ActualRoute.ToPath(), "Expected it to stay.");
    }

    [TestMethod]
    public async Task A_navigation_that_is_started_in_a_hidden_page_of_a_dialog_must_go_on_there_while_the_dialog_is_open()
    {
        var rules = new TaskCompletionSource<bool>();
        var (host, dialog, general) = await OpenSettingsAsync(
            isGeneralHidden: true,
            new GatedAuthorizationService(asked => asked.ToPath().EndsWith("Currency") ? rules.Task : null)
        );
        using var _ = host;
        var navigating = general.NavigateRouteAsync(this, "Currency").AsTask();

        rules.SetResult(true);
        var response = await navigating;

        Assert.IsTrue(response.Success, "Expected the page to be shown in the hidden page.");
        Assert.AreEqual("Currency", general.Selected, "Expected the item in the hidden page.");
        Assert.AreEqual("Form/!Settings/Advanced", host.Root.ActualRoute.ToPath(), "Expected the page on the screen to stay.");
    }

    [TestMethod]
    [DataRow(true, DisplayName = "in a page that is hidden")]
    [DataRow(false, DisplayName = "in the page that is shown")]
    public async Task A_navigation_that_waits_for_a_region_in_a_dialog_must_be_given_up_when_the_dialog_is_closed(bool isHidden)
    {
        var (host, dialog, general) = await OpenSettingsAsync(isHidden);
        using var _ = host;
        host.Plan.AttachesLate = segment => segment.Name == "Currency";
        var navigating = general.NavigateRouteAsync(this, "Currency/Symbol").AsTask();
        var isWaiting = !navigating.IsCompleted;

        dialog.CloseByUser();
        var response = await navigating.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsTrue(isWaiting, "Expected the navigation to wait for the region.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation in a dialog that is gone to be given up, without a wait for the time of the region.");
        Assert.AreEqual("Form", host.Root.ActualRoute.ToPath(), "Expected the page under the dialog.");
    }

    [TestMethod]
    public async Task A_route_with_a_dialog_in_a_page_that_a_dialog_covers_must_be_given_up_when_the_page_around_is_replaced_meanwhile()
    {
        var rules = new TaskCompletionSource<bool>();
        var (host, physical) = await OpenCoveredPhysical(rules: new GatedAuthorizationService(asked => asked.ToPath().EndsWith("!Edit") ? rules.Task : null));
        using var _ = host;
        var navigating = physical.NavigateRouteAsync(this, "Owned/!Edit").AsTask();
        var isWaiting = !navigating.IsCompleted;
        await host.Root.NavigateRouteAsync(this, "Login");

        rules.SetResult(true);
        var response = await navigating;

        Assert.IsTrue(isWaiting, "Expected the dialog to wait for its rules.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation in a page that is gone to be given up.");
        Assert.IsEmpty(OpenDialogs(host), "Expected no dialog over the newer page.");
        Assert.AreEqual("Login", host.Root.ActualRoute.ToPath(), "Expected the newer page.");
    }

    [TestMethod]
    [DataRow(true, DisplayName = "the page is hidden again")]
    [DataRow(false, DisplayName = "the page stays on the screen")]
    public async Task A_navigation_that_is_started_in_a_hidden_page_must_be_given_up_when_the_page_gets_another_value_and_the_first_one_again(bool isHiddenAgain)
    {
        var rules = new TaskCompletionSource<bool>();
        var isHeld = false;
        using var host = CreateHost(rules: new GatedAuthorizationService(asked => isHeld && asked.ToPath().EndsWith("Details") ? rules.Task : null));
        host.Plan.ChildNavigatorType = segment => segment.Name switch
        {
            "Form" => typeof(FakeSelectorNavigator),
            "Report" => typeof(FakeNavigator),
            _ => null
        };
        await host.Root.NavigateRouteAsync(this, "Form/Report/1");
        var region = (FakeNavigator)SelectorOf(host).ChildNavigator!;
        await SelectorOf(host).SelectByUserAsync("Mechanical");
        isHeld = true;
        var navigating = region.NavigateRouteAsync(this, "Details").AsTask();
        await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Report/2"));
        await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Report/1"));
        if (isHiddenAgain) await SelectorOf(host).SelectByUserAsync("Mechanical");

        rules.SetResult(true);
        var response = await navigating;

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation in the page that was replaced to be given up.");
        Assert.IsNull(region.NavigatedName, "Expected nothing that was asked for before the other value to be created in the region.");
        Assert.AreEqual(isHiddenAgain ? "Form/Mechanical" : "Form/Report/1", host.Root.ActualRoute.ToPath(), "Expected the newer page.");
    }

    /// <summary>
    /// Opens the building b1, whose page is the one of an item of the selector of Form, and then the item Mechanical, so
    /// that the building is hidden. The dialog Rename of the building uses the name of the data of the building for a
    /// value of its own.
    /// </summary>
    /// <returns>The host and the region inside the hidden page.</returns>
    private static async Task<(NavigationTestHost Host, FakeNavigator Building)> OpenHiddenBuildingAsync(BuildingServer server)
    {
        var host = NavigationTestHost.Create(
            (views, data, routes) =>
            {
                views.Register(new ViewMap<PageView>());
                data.Register<BuildingMap>();
                routes.Register((v, d) => [
                    new NameSegment("Form", v[typeof(PageView)], nested: [
                        new NameSegment("Mechanical"),
                        new NameSegment(
                            TestRoutes.Building,
                            v[typeof(PageView)],
                            new DataSegment(
                                TestRoutes.BuildingData,
                                d[typeof(Building)],
                                true,
                                new NameSegment("Menu", v[typeof(PageView)]),
                                new DialogSegment("Rename", v[typeof(PageView)], new DataSegment(TestRoutes.BuildingData, d[typeof(Building)]))))
                    ])
                ]);
            },
            services => services.AddSingleton(server));
        host.Plan.ChildNavigatorType = segment => segment.Name switch
        {
            "Form" => typeof(FakeSelectorNavigator),
            TestRoutes.Building => typeof(FakeNavigator),
            _ => null
        };
        await host.Root.NavigateRouteAsync(typeof(SelectorRegionTests), "Form");
        // Requested inside Form, whose own route has no building then
        await SelectorOf(host).NavigateRouteAsync(typeof(SelectorRegionTests), "Building/b1");
        var building = (FakeNavigator)SelectorOf(host).ChildNavigator!;
        await SelectorOf(host).SelectByUserAsync("Mechanical");
        return (host, building);
    }

    [TestMethod]
    public async Task A_page_that_is_shown_in_a_hidden_page_must_wait_for_the_entity_of_the_hidden_page()
    {
        var answer = new TaskCompletionSource<Building>();
        var (host, building) = await OpenHiddenBuildingAsync(new BuildingServer { Answer = _ => answer.Task });
        using var _ = host;

        var navigating = building.NavigateRouteAsync(this, "Menu").AsTask();
        var created = building.Requests.Count;
        answer.SetResult(new Building("b1", "Hall"));
        var response = await navigating;

        Assert.AreEqual(0, created, "Expected no page below the building before the building is loaded.");
        Assert.IsTrue(response.Success, "Expected the page to be shown inside the hidden page.");
        Assert.AreEqual("Form/Building/b1/Menu", response.Route.ToPath(), "Expected the route of the hidden page before it.");
        Assert.IsTrue(building.Requests.Single().Route.Data.ContainsKey(TestRoutes.BuildingData), "Expected the page to get the building, which the page on the screen does not have.");
    }

    [TestMethod]
    public async Task A_text_route_that_is_read_in_a_hidden_page_must_take_the_value_of_the_hidden_page()
    {
        var (host, building) = await OpenHiddenBuildingAsync(new BuildingServer());
        using var _ = host;

        var response = await building.NavigateRouteAsync(this, "!Rename");

        Assert.IsTrue(response.Success, "Expected the dialog to take the value that the text does not give from its page.");
        Assert.AreEqual("Form/Building/b1/!Rename/b1", response.Route.ToPath(), "Expected the building of the hidden page.");
    }

    [TestMethod]
    [DataRow("!Edit", "Form/Physical/Leased/!Edit", DisplayName = "a dialog")]
    [DataRow("Owned", "Form/Physical/Owned", DisplayName = "a page")]
    public async Task A_step_that_is_denied_in_a_hidden_page_must_keep_the_route_of_the_page_for_the_retry(string route, string requested)
    {
        var (host, physical) = await OpenHiddenPhysicalAsync(new PredicateAuthorizationService(asked => !asked.ToPath().EndsWith(route)));
        using var _ = host;

        var response = await physical.NavigateRouteAsync(this, route);

        var denied = Assert.IsInstanceOfType<NavigationDeniedResponse>(response, "Expected the rules to deny the step.");
        Assert.AreEqual(requested, denied.RequestedRoute!.ToPath(), "Expected the step in the page that it was requested in.");
    }

    [TestMethod]
    public async Task A_hidden_page_must_stay_in_the_route_of_its_region_when_a_view_in_the_region_is_not_loaded()
    {
        var (host, physical) = await OpenHiddenPhysicalAsync();
        using var _ = host;
        host.Plan.Loading = segment => segment.Name == "Owned" ? Task.FromException(new TimeoutException("The view was not loaded.")) : null;

        var response = await physical.NavigateRouteAsync(this, "Owned");

        Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the view that was not loaded to fail the navigation.");
        Assert.AreEqual("Form/Physical", physical.Route.ToPath(), "Expected the region to show nothing in its own page.");
    }

    /// <summary>
    /// Opens Form/Report/1/Details with a region of its own inside the page of Report.
    /// </summary>
    private static async Task<(NavigationTestHost Host, FakeNavigator Region)> OpenReport(bool canClear)
    {
        var host = CreateHost();
        host.Plan.ChildNavigatorType = segment => segment.Name switch
        {
            "Form" => typeof(FakeSelectorNavigator),
            "Report" => typeof(FakeNavigator),
            _ => null
        };
        host.Plan.CanClear = _ => canClear;
        await host.Root.NavigateRouteAsync(typeof(SelectorRegionTests), "Form/Report/1/Details");
        return (host, (FakeNavigator)SelectorOf(host).ChildNavigator!);
    }

    /// <summary>
    /// Skips a page that is shown already, as a selector skips the item that is selected.
    /// </summary>
    private static NavigationResult? SkipShownPage(FakeNavigator navigator, NavigationRequest request)
     => navigator.NavigatedName == request.NameSegment.Name
        ? new NavigationResult(request, isSkipped: true)
        : null;

    [TestMethod]
    [DataRow("Form/Report/2", null, DisplayName = "the route ends at the value")]
    [DataRow("Form/Report/2/Details", "Details", DisplayName = "the route shows a page below the value")]
    public async Task A_move_to_another_value_of_a_page_whose_item_stays_selected_must_empty_what_the_page_showed_for_the_value_before(
        string target,
        string? below
    )
    {
        var (host, region) = await OpenReport(canClear: true);
        using var _ = host;
        host.Plan.Intercept = SkipShownPage;

        var response = await host.Root.NavigateToAsync(this, host.Root.ParseRoute(target));

        Assert.IsTrue(response.Success, "Expected the page of the value to be shown.");
        Assert.AreEqual(target, response.Route.ToPath(), "Expected the response to name what is shown.");
        Assert.AreEqual(target, host.Root.Journal.Current!.Path, "Expected the history to have it.");
        Assert.AreEqual(1, region.ClearCount, "Expected the region to be emptied of the page of the value before.");
        Assert.AreEqual(below, region.NavigatedName, "Expected only the pages of the new value in the region.");
    }

    [TestMethod]
    public async Task A_move_to_another_value_of_a_page_whose_item_stays_selected_must_fail_when_what_the_page_showed_for_the_value_before_cannot_be_emptied()
    {
        var (host, _) = await OpenReport(canClear: false);
        using var _ = host;

        var response = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Report/2"));

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the move to fail.");
        Assert.AreSequenceEqual(new[] { "The region that shows 'Form/Report/1/Details' cannot be emptied to show 'Form/Report/2'" }, failed.Errors, "Expected the reason.");
    }

    /// <summary>
    /// Creates a host in which the page of Report has a region of its own.
    /// </summary>
    private static NavigationTestHost CreateReportHost(bool isReportValueOptional)
    {
        var host = CreateHost(isReportValueOptional: isReportValueOptional);
        host.Plan.ChildNavigatorType = segment => segment.Name switch
        {
            "Form" => typeof(FakeSelectorNavigator),
            "Report" => typeof(FakeNavigator),
            _ => null
        };
        return host;
    }

    [TestMethod]
    [DataRow("Form/Report/1", "Form/Report/2", false, DisplayName = "the value changes")]
    [DataRow("Form/Report/1", "Form/Report", true, DisplayName = "the value is left out")]
    [DataRow("Form/Report", "Form/Report/2", true, DisplayName = "the value is added")]
    public async Task A_move_to_another_value_of_a_page_whose_region_shows_no_page_must_give_the_region_the_value(
        string shown,
        string target,
        bool isValueOptional
    )
    {
        using var host = CreateReportHost(isValueOptional);
        await host.Root.NavigateRouteAsync(this, shown);

        var response = await host.Root.NavigateToAsync(this, host.Root.ParseRoute(target));

        Assert.IsTrue(response.Success, "Expected the page of the value to be shown.");
        Assert.AreEqual(target, response.Route.ToPath(), "Expected the response to name what is shown.");
        Assert.AreEqual(target, host.Root.ActualRoute.ToPath(), "Expected the region to have the value of its page.");
        Assert.AreEqual(target, host.Root.Journal.Current!.Path, "Expected the history to have it.");
    }

    [TestMethod]
    public async Task A_move_that_leaves_out_the_optional_value_of_a_page_must_empty_what_the_page_showed_for_the_value()
    {
        using var host = CreateReportHost(isReportValueOptional: true);
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, "Form/Report/1/Details");
        var region = (FakeNavigator)SelectorOf(host).ChildNavigator!;

        var response = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Report"));

        Assert.IsTrue(response.Success, "Expected the page without the value to be shown.");
        Assert.AreEqual("Form/Report", response.Route.ToPath(), "Expected the response to name what is shown.");
        Assert.AreEqual(1, region.ClearCount, "Expected the region to be emptied of the page of the value.");
        Assert.IsNull(region.NavigatedName, "Expected the page of the value to be gone from the region.");
    }

    [TestMethod]
    [DataRow(true, DisplayName = "an optional value")]
    [DataRow(false, DisplayName = "a mandatory value")]
    public async Task A_page_with_a_value_that_the_user_selects_again_must_keep_what_is_shown_below_it(bool isValueOptional)
    {
        using var host = CreateReportHost(isValueOptional);
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, "Form/Report/1/Details");
        var region = (FakeNavigator)SelectorOf(host).ChildNavigator!;
        await SelectorOf(host).SelectByUserAsync("Mechanical");

        var response = await SelectorOf(host).SelectByUserAsync("Report");

        Assert.IsTrue(response.Success, "Expected the page to be shown.");
        Assert.AreEqual("Form/Report/1/Details", host.Root.ActualRoute.ToPath(), "Expected the route to have what the region of the page shows.");
        Assert.AreEqual(0, region.ClearCount, "Expected the region to keep the page of the value.");
    }

    [TestMethod]
    [DataRow(true, DisplayName = "an optional value")]
    [DataRow(false, DisplayName = "a mandatory value")]
    public async Task A_page_with_a_value_that_the_user_selects_again_must_keep_the_value_for_a_region_that_it_attaches_again(bool isValueOptional)
    {
        using var host = CreateReportHost(isValueOptional);
        await host.Root.NavigateRouteAsync(this, "Form/Report/1/Details");
        var selector = SelectorOf(host);
        await selector.SelectByUserAsync("Mechanical");
        await selector.SelectByUserAsync("Report");
        await selector.SelectByUserAsync("Mechanical");
        // The control of the region is loaded again while the page is hidden, and shows what it showed before
        selector.DetachRegion("Report");
        RestoreShown(selector.AttachRegion("Report"), "Details");

        var response = await selector.SelectByUserAsync("Report");

        Assert.IsTrue(response.Success, "Expected the page to be shown.");
        Assert.AreEqual("Form/Report/1/Details", host.Root.ActualRoute.ToPath(), "Expected the route to have what the region of the page shows for the value.");
        Assert.AreEqual("Form/Report/1/Details", host.Root.Journal.Current!.Path, "Expected the history to have it too.");
    }

    [TestMethod]
    [DataRow(true, DisplayName = "an optional value")]
    [DataRow(false, DisplayName = "a mandatory value")]
    public async Task A_page_with_a_value_and_no_region_that_the_user_selects_again_must_keep_the_value(bool isValueOptional)
    {
        using var host = CreateHost(isReportValueOptional: isValueOptional);
        await host.Root.NavigateRouteAsync(this, "Form/Report/1");
        await SelectorOf(host).SelectByUserAsync("Mechanical");

        var response = await SelectorOf(host).SelectByUserAsync("Report");

        Assert.AreEqual("Form/Report/1", response.Route.ToPath(), "Expected the response to name the value that the page still shows.");
        Assert.AreEqual("Form/Report/1", host.Root.ActualRoute.ToPath(), "Expected the page to keep its value.");
        Assert.AreEqual("Form/Report/1", host.Root.Journal.Current!.Path, "Expected the history to have it too.");
    }

    [TestMethod]
    public async Task A_page_that_the_user_selects_again_must_keep_the_entity_of_its_value()
    {
        var (host, building) = await OpenHiddenBuildingAsync(new BuildingServer());
        using var _ = host;
        var entity = building.Route.Data[TestRoutes.BuildingData];

        await SelectorOf(host).SelectByUserAsync(TestRoutes.Building);

        Assert.AreSame(entity, SelectorOf(host).Route.Data[TestRoutes.BuildingData], "Expected the handle that the page has, so that the building is not loaded again.");
    }

    [TestMethod]
    public async Task A_page_whose_optional_value_a_route_left_out_must_stay_without_it_when_the_user_selects_the_page_again()
    {
        using var host = CreateHost(isReportValueOptional: true);
        await host.Root.NavigateRouteAsync(this, "Form/Report/1");
        await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Report"));
        await SelectorOf(host).SelectByUserAsync("Mechanical");

        await SelectorOf(host).SelectByUserAsync("Report");

        Assert.AreEqual("Form/Report", host.Root.ActualRoute.ToPath(), "Expected no value that the last route to the page did not have.");
    }

    [TestMethod]
    public async Task A_page_that_the_user_selects_again_must_keep_what_its_caller_gave()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Mechanical");
        var selector = SelectorOf(host);
        await selector.NavigateRouteAsync(this, "Report/1", NavigationData.Empty.Add("Filter", "open"));

        await selector.SelectByUserAsync("Mechanical");
        var other = selector.Route.Data.ContainsKey("Filter");
        await selector.SelectByUserAsync("Report");

        Assert.IsFalse(other, "Expected another page not to get what the caller gave for the page.");
        Assert.AreEqual("open", selector.Route.Data.TryGetValue("Filter", out var given) ? given : null, "Expected the page that is shown again to keep what it was shown with.");
    }

    [TestMethod]
    public async Task A_page_that_the_user_selects_again_must_get_the_data_that_the_page_around_the_selector_has_now()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form");
        await SelectorOf(host).NavigateRouteAsync(this, "Physical", NavigationData.Empty.Add("Filter", "old"));
        var physical = (FakeSelectorNavigator)SelectorOf(host).ChildNavigator!;
        await physical.SelectByUserAsync("Leased");
        await physical.SelectByUserAsync("Rented");
        await SelectorOf(host).NavigateRouteAsync(this, "Physical", NavigationData.Empty.Add("Filter", "new"));

        await physical.SelectByUserAsync("Leased");

        Assert.AreEqual("new", physical.Route.Data["Filter"], "Expected the page to keep only its own data.");
    }

    [TestMethod]
    public async Task An_item_must_not_keep_its_value_when_the_page_around_its_selector_gets_another_value()
    {
        using var host = NavigationTestHost.Create((views, _, routes) =>
        {
            views.Register(new ViewMap<PageView>());
            routes.Register((v, _) => [
                new NameSegment("Form", v[typeof(PageView)], nested: [
                    new NameSegment(
                        "Building",
                        v[typeof(PageView)],
                        new DataSegment(
                            "BuildingId",
                            null,
                            true,
                            new NameSegment("Summary"),
                            new NameSegment("Report", v[typeof(PageView)], new DataSegment("ReportId", null, false))))
                ])
            ]);
        });
        host.Plan.ChildNavigatorType = segment => segment.Name is "Form" or "Building" ? typeof(FakeSelectorNavigator) : null;
        await host.Root.NavigateRouteAsync(this, "Form/Building/b1/Report/7");
        var building = (FakeSelectorNavigator)SelectorOf(host).ChildNavigator!;
        await building.SelectByUserAsync("Summary");
        await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Building/b2"));

        await building.SelectByUserAsync("Report");

        Assert.AreEqual("Form/Building/b2/Report", host.Root.ActualRoute.ToPath(), "Expected no report of the building before.");
    }

    /// <summary>
    /// Does what the control of a selector does when it is taken off the screen and loaded again: its region is detached,
    /// and the control, which still has the pages of its items, gets another one.
    /// </summary>
    /// <param name="selector">The navigator of the region that the control had.</param>
    /// <param name="attach">Attaches the new region.</param>
    /// <param name="selected">The name of the item that the control shows then, or <see langword="null"/> if it has lost its selection.</param>
    /// <returns>The navigator of the new region.</returns>
    private static FakeSelectorNavigator LoadAgain(FakeSelectorNavigator selector, Func<Navigator> attach, string? selected)
    {
        selector.Region.IsDetached = true;
        var loaded = (FakeSelectorNavigator)attach();
        loaded.RestoreShown(selector.ItemPages);
        if (selected is not null) loaded.RestoreSelection(selected);
        return loaded;
    }

    private static FakeSelectorNavigator LoadFormAgain(NavigationTestHost host, string? selected)
     => LoadAgain(SelectorOf(host), ((FakeNavigator)host.Root).AttachRegion, selected);

    [TestMethod]
    [DataRow("Mechanical", true, DisplayName = "an optional value")]
    [DataRow("Mechanical", false, DisplayName = "a mandatory value")]
    [DataRow(null, true, DisplayName = "a control that has lost its selection")]
    public async Task A_hidden_page_must_keep_its_value_when_the_control_of_its_selector_is_loaded_again(string? selected, bool isValueOptional)
    {
        using var host = CreateHost(isReportValueOptional: isValueOptional);
        await host.Root.NavigateRouteAsync(this, "Form/Report/1");
        await SelectorOf(host).SelectByUserAsync("Mechanical");

        var selector = LoadFormAgain(host, selected);
        var response = await selector.SelectByUserAsync("Report");

        Assert.IsTrue(response.Success, "Expected the page to be shown.");
        Assert.AreEqual("Form/Report/1", host.Root.ActualRoute.ToPath(), "Expected the value that the page still shows.");
        Assert.AreEqual("Form/Report/1", host.Root.Journal.Current!.Path, "Expected the history to have it too.");
    }

    [TestMethod]
    public async Task A_page_that_a_control_shows_when_it_is_loaded_again_must_keep_its_value_when_the_user_selects_it_again()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Report/1");

        var selector = LoadFormAgain(host, "Report");
        var loaded = host.Root.ActualRoute.ToPath();
        await selector.SelectByUserAsync("Mechanical");
        await selector.SelectByUserAsync("Report");

        Assert.AreEqual("Form/Report/1", loaded, "Expected the value that the page still shows.");
        Assert.AreEqual("Form/Report/1", host.Root.ActualRoute.ToPath(), "Expected it also after another item was selected.");
    }

    [TestMethod]
    public async Task A_page_that_is_selected_while_the_control_has_no_region_must_have_its_value_when_the_control_is_loaded_again()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Report/1");
        await SelectorOf(host).SelectByUserAsync("Mechanical");

        LoadFormAgain(host, "Report");

        Assert.AreEqual("Form/Report/1", host.Root.ActualRoute.ToPath(), "Expected the value that the page was shown for last.");
    }

    [TestMethod]
    [DataRow(true, DisplayName = "an optional value")]
    [DataRow(false, DisplayName = "a mandatory value")]
    public async Task A_region_inside_a_hidden_page_must_get_the_value_of_the_page_when_the_controls_are_loaded_again(bool isValueOptional)
    {
        using var host = CreateReportHost(isValueOptional);
        await host.Root.NavigateRouteAsync(this, "Form/Report/1/Details");
        await SelectorOf(host).SelectByUserAsync("Mechanical");

        var selector = LoadFormAgain(host, "Mechanical");
        RestoreShown(selector.AttachRegion("Report"), "Details");
        var response = await selector.SelectByUserAsync("Report");

        Assert.IsTrue(response.Success, "Expected the page to be shown.");
        Assert.AreEqual("Form/Report/1/Details", host.Root.ActualRoute.ToPath(), "Expected what the region of the page shows for the value.");
        Assert.AreEqual("Form/Report/1/Details", host.Root.Journal.Current!.Path, "Expected the history to have it too.");
    }

    [TestMethod]
    public async Task A_navigation_in_a_page_that_a_control_shows_when_it_is_loaded_again_must_go_on_when_the_page_is_hidden_and_shown()
    {
        var rules = new TaskCompletionSource<bool>();
        using var host = NavigationTestHost.Create(
            (views, _, routes) =>
            {
                views.Register(new ViewMap<PageView>());
                routes.Register((v, _) => [
                    new NameSegment("Form", v[typeof(PageView)], nested: [
                        new NameSegment("Building", v[typeof(PageView)], new DataSegment("BuildingId", null, true,
                            new NameSegment("Summary"),
                            new NameSegment("Leased", nested: [new NameSegment("Contract")])))
                    ])
                ]);
            },
            services => services
                .RemoveAll<IAuthorizationService>()
                .AddSingleton<IAuthorizationService>(new GatedAuthorizationService(asked => asked.ToPath().EndsWith("Contract") ? rules.Task : null))
        );
        host.Plan.ChildNavigatorType = segment => segment.NestedAfterData.Length > 0 ? typeof(FakeSelectorNavigator) : null;
        await host.Root.NavigateRouteAsync(this, "Form/Building/b1/Leased");
        var before = (FakeSelectorNavigator)SelectorOf(host).ChildNavigator!;
        // The control is off the screen while the page around it gets another value, so its page is for that value then
        before.Region.IsDetached = true;
        await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Building/b2"));
        var building = LoadAgain(before, () => SelectorOf(host).AttachRegion("Building"), "Leased");
        var leased = building.AttachRegion("Leased");
        var loaded = host.Root.ActualRoute.ToPath();
        await building.SelectByUserAsync("Summary");

        var navigating = leased.NavigateRouteAsync(this, "Contract").AsTask();
        await building.SelectByUserAsync("Leased");
        rules.SetResult(true);
        var response = await navigating;

        Assert.AreEqual("Form/Building/b2/Leased", loaded, "Expected the page that the control shows.");
        Assert.IsTrue(response.Success, "Expected the page that is shown again to be the one that the navigation was started in.");
        Assert.AreEqual("Form/Building/b2/Leased/Contract", host.Root.ActualRoute.ToPath(), "Expected the page of the navigation.");
    }

    [TestMethod]
    [DataRow("Form/Report", "Form/Report/2", DisplayName = "the value is added")]
    [DataRow("Form/Report/2", "Form/Report", DisplayName = "the value is left out")]
    public async Task A_move_that_only_adds_or_leaves_out_the_optional_value_of_a_page_must_show_the_target(string shown, string target)
    {
        var time = new FakeTimeProvider();
        using var host = CreateHost(time, isReportValueOptional: true);
        await host.Root.NavigateRouteAsync(this, shown);

        var moving = host.Root.NavigateToAsync(this, host.Root.ParseRoute(target)).AsTask();
        // A move that waits for a region that no page attaches fails when the time is over
        time.Advance(RegionTimeout);
        var response = await moving;

        Assert.IsTrue(response.Success, "Expected the page to be shown.");
        Assert.AreEqual(target, response.Route.ToPath(), "Expected the response to name what is shown.");
        Assert.AreEqual(target, host.Root.Journal.Current!.Path, "Expected the history to have it.");
    }

    [TestMethod]
    [DataRow("Form/Mechanical/!Note", "Form/Mechanical/!Note/2", DisplayName = "the value of the dialog is added")]
    [DataRow("Form/Mechanical/!Note/2", "Form/Mechanical/!Note", DisplayName = "the value of the dialog is left out")]
    public async Task A_move_that_only_adds_or_leaves_out_the_optional_value_of_a_dialog_must_show_the_target(string shown, string target)
    {
        var time = new FakeTimeProvider();
        using var host = CreateHost(time, hasNoteOptionalValue: true);
        await host.Root.NavigateToAsync(this, host.Root.ParseRoute(shown));

        var moving = host.Root.NavigateToAsync(this, host.Root.ParseRoute(target)).AsTask();
        time.Advance(RegionTimeout);
        var response = await moving;

        Assert.IsTrue(response.Success, "Expected the dialog to be shown.");
        Assert.AreEqual(target, response.Route.ToPath(), "Expected the response to name what is shown.");
        Assert.AreEqual(target, host.Root.Journal.Current!.Path, "Expected the history to have it.");
    }

    [TestMethod]
    public async Task A_move_that_adds_the_optional_value_of_a_page_with_a_region_must_show_the_page_below_in_that_region()
    {
        var time = new FakeTimeProvider();
        using var host = CreateHost(time, isReportValueOptional: true);
        host.Plan.ChildNavigatorType = segment => segment.Name switch
        {
            "Form" => typeof(FakeSelectorNavigator),
            "Report" => typeof(FakeNavigator),
            _ => null
        };
        await host.Root.NavigateRouteAsync(this, "Form/Report");
        var region = (FakeNavigator)SelectorOf(host).ChildNavigator!;

        var moving = host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Report/2/Details")).AsTask();
        time.Advance(RegionTimeout);
        var response = await moving;

        Assert.IsTrue(response.Success, "Expected the page of the value and the page below it to be shown.");
        Assert.AreEqual("Form/Report/2/Details", response.Route.ToPath(), "Expected the response to name what is shown.");
        Assert.AreEqual("Details", region.NavigatedName, "Expected the page below in the region of the page.");
        Assert.DoesNotContain(step => step.Navigator == region && step.Request.RouteSegment.Name == "ReportId", host.Plan.Navigated, "Expected the value to stay a value of the page.");
    }

    /// <summary>
    /// Opens Form/Report/1 and the dialog Note over it. The page attaches its region only after that, and the control of
    /// the region shows the page Details already.
    /// </summary>
    private static async Task<(NavigationTestHost Host, FakeNavigator Region, FakeDialogNavigator Dialog)> OpenReportUnderDialogAsync(
        bool canClear = true,
        bool isReportValueOptional = false
    )
    {
        var host = CreateReportHost(isReportValueOptional);
        host.Plan.CanClear = _ => canClear;
        host.Plan.AttachesLate = segment => segment.Name == "Report";
        await host.Root.NavigateRouteAsync(typeof(SelectorRegionTests), "Form/Report/1");
        await SelectorOf(host).NavigateRouteAsync(typeof(SelectorRegionTests), "!Note");
        var dialog = Assert.IsInstanceOfType<FakeDialogNavigator>(SelectorOf(host).ChildNavigator, "Expected the dialog over the page.");
        var region = (FakeNavigator)SelectorOf(host).AttachRegion("Report");
        RestoreShown(region, "Details");
        return (host, region, dialog);
    }

    [TestMethod]
    [DataRow(false, "Form/Report/2", DisplayName = "the value changes")]
    [DataRow(true, "Form/Report", DisplayName = "the value is left out")]
    public async Task A_route_to_another_value_of_a_page_under_a_dialog_must_close_the_dialog_and_empty_what_the_page_showed_under_it(
        bool isLeftOut,
        string shown
    )
    {
        var (host, region, dialog) = await OpenReportUnderDialogAsync(isReportValueOptional: isLeftOut);
        using var _ = host;
        var selector = SelectorOf(host);

        var response = isLeftOut ? await SelectAsync(selector, "Report") : await selector.NavigateRouteAsync(this, "Report/2");

        Assert.IsTrue(response.Success, "Expected the page of the value to be shown.");
        Assert.IsFalse(dialog.IsOpen, "Expected the dialog of the value before not to stay on the screen.");
        Assert.AreEqual(1, region.ClearCount, "Expected the region to be emptied of the page of the value before.");
        Assert.AreEqual(shown, response.Route.ToPath(), "Expected the response to name what is shown.");
        Assert.AreEqual(shown, host.Root.ActualRoute.ToPath(), "Expected the page of the value without the dialog.");
        Assert.AreEqual(shown, host.Root.Journal.Current!.Path, "Expected the history to have it too.");
    }

    [TestMethod]
    public async Task A_route_to_another_value_of_a_page_under_a_dialog_must_fail_when_what_the_page_showed_under_the_dialog_cannot_be_emptied()
    {
        var (host, _, _) = await OpenReportUnderDialogAsync(canClear: false);
        using var _ = host;

        var response = await SelectorOf(host).NavigateRouteAsync(this, "Report/2");

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the route to fail.");
        Assert.AreSequenceEqual(new[] { "The region that shows 'Form/Report/1/Details' cannot be emptied to show 'Form/Report/2'" }, failed.Errors, "Expected the reason.");
    }

    [TestMethod]
    public async Task A_route_to_another_value_of_a_page_under_a_dialog_that_does_not_close_must_fail_and_change_nothing()
    {
        var (host, region, dialog) = await OpenReportUnderDialogAsync();
        using var _ = host;
        dialog.RefusesToClose = true;

        var response = await SelectorOf(host).NavigateRouteAsync(this, "Report/2");
        var route = host.Root.ActualRoute.ToPath();
        dialog.CloseByUser();

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the route to fail.");
        Assert.AreSequenceEqual(new[] { "The dialog 'Note' did not close" }, failed.Errors, "Expected the reason.");
        Assert.AreEqual("Form/Report/1/!Note", route, "Expected the dialog to stay over the page of its value.");
        Assert.AreEqual(0, region.ClearCount, "Expected the region to keep what it shows under a dialog that stays.");
        Assert.AreEqual("Form/Report/1/Details", host.Root.ActualRoute.ToPath(), "Expected the page to keep its value and its pages after the dialog closed.");
    }

    [TestMethod]
    [DataRow("Report/1/Details", 0, DisplayName = "the same value")]
    [DataRow("Report/2/Details", 1, DisplayName = "another value")]
    public async Task A_route_that_goes_on_below_a_page_under_a_dialog_must_close_the_dialog(string route, int clearCount)
    {
        var (host, region, dialog) = await OpenReportUnderDialogAsync();
        using var _ = host;

        var response = await SelectorOf(host).NavigateRouteAsync(this, route);

        Assert.IsTrue(response.Success, "Expected the page below to be shown.");
        Assert.IsFalse(dialog.IsOpen, "Expected the dialog not to stay over the page of the route.");
        Assert.AreEqual("Details", region.NavigatedName, "Expected the page in the region that was under the dialog.");
        Assert.AreEqual(clearCount, region.ClearCount, "Expected the region to be emptied only of the pages of another value.");
        Assert.AreEqual($"Form/{route}", host.Root.ActualRoute.ToPath(), "Expected the whole route to be shown.");
        Assert.AreEqual($"Form/{route}", host.Root.Journal.Current!.Path, "Expected the history to have it too.");
    }

    [TestMethod]
    public async Task A_dialog_of_a_route_must_take_the_place_of_the_dialog_that_is_open_over_the_page_of_the_route()
    {
        var (host, _, dialog) = await OpenReportUnderDialogAsync();
        using var _ = host;

        var response = await SelectorOf(host).NavigateRouteAsync(this, "Report/2/!Note");

        Assert.IsTrue(response.Success, "Expected the dialog of the route to be opened.");
        Assert.IsFalse(dialog.IsOpen, "Expected the dialog before to be closed.");
        Assert.IsTrue(Assert.IsInstanceOfType<FakeDialogNavigator>(host.Root.LeafNavigator, "Expected a dialog over the page.").IsOpen, "Expected the dialog of the route to be open.");
        Assert.AreEqual("Form/Report/2/!Note", host.Root.ActualRoute.ToPath(), "Expected the dialog over the page of the route.");
        Assert.AreEqual("Form/Report/2/!Note", host.Root.Journal.Current!.Path, "Expected the history to have it too.");
    }

    [TestMethod]
    public async Task A_dialog_of_a_route_must_take_the_place_of_the_dialog_that_is_open_over_a_page_inside_the_page_of_the_route()
    {
        var (host, region, dialog) = await OpenReportWithDialog();
        using var _ = host;

        var response = await SelectorOf(host).NavigateRouteAsync(this, "Report/1/!Note");

        Assert.IsTrue(response.Success, "Expected the dialog of the route to be opened.");
        Assert.IsFalse(dialog.IsOpen, "Expected the dialog before to be closed.");
        Assert.IsTrue(Assert.IsInstanceOfType<FakeDialogNavigator>(region.ChildNavigator, "Expected a dialog over the page inside.").IsOpen, "Expected the dialog of the route to be open.");
        Assert.AreEqual(0, region.ClearCount, "Expected the page inside to stay, as it does when a dialog is opened over it.");
        Assert.AreEqual("Form/Report/1/Details/!Note", host.Root.ActualRoute.ToPath(), "Expected one dialog in the route.");
    }

    [TestMethod]
    public async Task A_dialog_over_the_last_page_of_a_route_must_stay_when_the_selectors_show_the_pages_of_the_route_already()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Physical/Leased");
        await SelectorOf(host).ChildNavigator!.NavigateRouteAsync(this, "!Edit");
        var dialog = Assert.IsInstanceOfType<FakeDialogNavigator>(host.Root.LeafNavigator, "Expected the dialog over the last page.");

        var response = await SelectorOf(host).NavigateRouteAsync(this, "Physical/Leased");

        Assert.IsTrue(response.Success, "Expected the pages to be shown.");
        Assert.IsTrue(dialog.IsOpen, "Expected the dialog to stay over the page that stays.");
        Assert.AreEqual("Form/Physical/Leased/!Edit", host.Root.ActualRoute.ToPath(), "Expected the dialog to stay in the route.");
    }

    [TestMethod]
    public async Task A_page_must_keep_a_mandatory_value_that_a_route_to_the_page_does_not_give()
    {
        var (host, region) = await OpenHiddenReport(canClear: true);
        using var _ = host;

        var response = await SelectAsync(SelectorOf(host), "Report");

        Assert.IsTrue(response.Success, "Expected the page to be shown.");
        Assert.AreEqual("Form/Report/1/Details", host.Root.ActualRoute.ToPath(), "Expected the page for the value that it has, because it cannot be shown without one.");
        Assert.AreEqual(0, region.ClearCount, "Expected the region to keep the page of the value.");
    }

    [TestMethod]
    [DataRow(true, true, DisplayName = "an optional value, selected by the user")]
    [DataRow(false, true, DisplayName = "a mandatory value, selected by the user")]
    [DataRow(false, false, DisplayName = "a route")]
    public async Task A_dialog_over_a_page_with_a_value_must_stay_when_the_page_is_shown_again_for_the_value(bool isValueOptional, bool isSelectedByUser)
    {
        var (host, region, dialog) = await OpenReportUnderDialogAsync(isReportValueOptional: isValueOptional);
        using var _ = host;
        var selector = SelectorOf(host);

        var response = isSelectedByUser ? await selector.SelectByUserAsync("Report") : await selector.NavigateRouteAsync(this, "Report/1");
        var isOpen = dialog.IsOpen;
        var route = host.Root.ActualRoute.ToPath();
        dialog.CloseByUser();

        Assert.IsTrue(response.Success, "Expected the page to be shown.");
        Assert.IsTrue(isOpen, "Expected the dialog to stay over the page that stays.");
        Assert.AreEqual("Form/Report/1/!Note", route, "Expected the dialog to stay in the route.");
        Assert.AreEqual(0, region.ClearCount, "Expected the region to keep what it shows.");
        Assert.AreEqual("Form/Report/1/Details", host.Root.ActualRoute.ToPath(), "Expected what the region shows after the dialog closed.");
    }

    /// <summary>
    /// Opens Form/Report/1/Details with a region of its own inside the page of Report, and the dialog Note over it.
    /// </summary>
    private static async Task<(NavigationTestHost Host, FakeNavigator Region, FakeDialogNavigator Dialog)> OpenReportWithDialog()
    {
        var (host, region) = await OpenReport(canClear: true);
        await SelectorOf(host).NavigateRouteAsync(typeof(SelectorRegionTests), "!Note");
        var dialog = Assert.IsInstanceOfType<FakeDialogNavigator>(region.ChildNavigator, "Expected the dialog over the pages of the value.");
        return (host, region, dialog);
    }

    [TestMethod]
    public async Task A_move_whose_region_gets_a_dialog_while_its_emptying_waits_must_keep_the_region_and_the_dialog()
    {
        var (host, region) = await OpenReport(canClear: true);
        using var _ = host;
        var queue = new TaskCompletionSource();
        host.Services.GetRequiredService<ImmediateDispatcher>().HoldNextAction = queue.Task;
        var moving = host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Report/1")).AsTask();
        Assert.IsFalse(moving.IsCompleted, "Expected the move to wait for the thread.");
        Assert.AreEqual(0, region.ClearCount, "Expected the region not to be emptied yet.");

        // A newer navigation opens a dialog over the pages of the region, which does not replace the page that the move keeps
        await SelectorOf(host).NavigateRouteAsync(this, "!Note");
        var dialog = Assert.IsInstanceOfType<FakeDialogNavigator>(region.ChildNavigator, "Expected the dialog over the pages of the region.");
        queue.SetResult();
        var response = await moving.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsTrue(dialog.IsOpen, "Expected the dialog to stay open.");
        Assert.AreSame(dialog, region.ChildNavigator, "Expected the region not to drop a dialog that stays on the screen from the route.");
        Assert.AreEqual(0, region.ClearCount, "Expected the region not to be emptied under a dialog.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the move to be given up.");
    }

    [TestMethod]
    public async Task A_route_to_another_value_of_a_page_whose_item_stays_selected_must_close_a_dialog_over_what_the_page_showed_for_the_value_before()
    {
        var (host, region, dialog) = await OpenReportWithDialog();
        using var _ = host;

        var response = await SelectorOf(host).NavigateRouteAsync(this, "Report/2");

        Assert.IsTrue(response.Success, "Expected the page of the value to be shown.");
        Assert.IsFalse(dialog.IsOpen, "Expected the dialog not to stay on the screen when the route no longer has it.");
        Assert.AreEqual(1, region.ClearCount, "Expected the region to be emptied of the page of the value before.");
        Assert.AreEqual("Form/Report/2", host.Root.ActualRoute.ToPath(), "Expected the page of the value without the dialog.");
        Assert.AreEqual("Form/Report/2", host.Root.Journal.Current!.Path, "Expected the history to have it too.");
    }

    [TestMethod]
    public async Task A_route_to_another_value_of_a_page_whose_item_stays_selected_must_fail_when_a_dialog_over_what_the_page_showed_for_the_value_before_does_not_close()
    {
        var (host, region, dialog) = await OpenReportWithDialog();
        using var _ = host;
        dialog.RefusesToClose = true;

        var response = await SelectorOf(host).NavigateRouteAsync(this, "Report/2");

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the route to fail.");
        Assert.AreSequenceEqual(new[] { "The dialog 'Note' did not close" }, failed.Errors, "Expected the reason.");
        Assert.AreEqual(0, region.ClearCount, "Expected the region to keep what it shows under a dialog that stays.");
        Assert.AreEqual("Form/Report/1/Details/!Note", host.Root.ActualRoute.ToPath(), "Expected the dialog to stay in the route.");
    }

    /// <summary>
    /// Opens Form/Report/1, whose page has a region that shows no page, with the dialog Note over that region.
    /// </summary>
    private static async Task<(NavigationTestHost Host, FakeNavigator Region, FakeDialogNavigator Dialog)> OpenEmptyReportWithDialog()
    {
        var host = CreateReportHost(isReportValueOptional: false);
        await host.Root.NavigateRouteAsync(typeof(SelectorRegionTests), "Form/Report/1");
        var region = (FakeNavigator)SelectorOf(host).ChildNavigator!;
        await SelectorOf(host).NavigateRouteAsync(typeof(SelectorRegionTests), "!Note");
        var dialog = Assert.IsInstanceOfType<FakeDialogNavigator>(region.ChildNavigator, "Expected the dialog over the region.");
        return (host, region, dialog);
    }

    [TestMethod]
    public async Task A_route_to_another_value_of_a_page_whose_item_stays_selected_must_close_a_dialog_over_its_region_that_shows_no_page()
    {
        var (host, _, dialog) = await OpenEmptyReportWithDialog();
        using var _ = host;

        var response = await SelectorOf(host).NavigateRouteAsync(this, "Report/2");

        Assert.IsTrue(response.Success, "Expected the page of the value to be shown.");
        Assert.IsFalse(dialog.IsOpen, "Expected the dialog of the value before not to stay on the screen.");
        Assert.AreEqual("Form/Report/2", response.Route.ToPath(), "Expected the response to name what is shown.");
        Assert.AreEqual("Form/Report/2", host.Root.ActualRoute.ToPath(), "Expected the page of the value without the dialog.");
        Assert.AreEqual("Form/Report/2", host.Root.Journal.Current!.Path, "Expected the history to have it too.");
    }

    [TestMethod]
    public async Task A_route_to_another_value_of_a_page_whose_item_stays_selected_must_fail_when_a_dialog_over_its_region_that_shows_no_page_does_not_close()
    {
        var (host, _, dialog) = await OpenEmptyReportWithDialog();
        using var _ = host;
        dialog.RefusesToClose = true;

        var response = await SelectorOf(host).NavigateRouteAsync(this, "Report/2");

        var failed = Assert.IsInstanceOfType<NavigationFailedResponse>(response, "Expected the route to fail.");
        Assert.AreSequenceEqual(new[] { "The dialog 'Note' did not close" }, failed.Errors, "Expected the reason.");
        Assert.IsTrue(dialog.IsOpen, "Expected the dialog to stay open.");
        Assert.AreEqual("Form/Report/1/!Note", host.Root.ActualRoute.ToPath(), "Expected the dialog to stay in the route.");
    }

    [TestMethod]
    [DataRow("Form/Report/1/Details", DisplayName = "the region shows a page")]
    [DataRow("Form/Report/1", DisplayName = "the region shows no page")]
    public async Task A_page_must_get_another_value_in_the_same_work_of_the_thread_that_empties_its_region(string shown)
    {
        using var host = CreateReportHost(isReportValueOptional: false);
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, shown);
        var region = (FakeNavigator)SelectorOf(host).ChildNavigator!;
        var dispatcher = host.Services.GetRequiredService<ImmediateDispatcher>();
        // Whatever the thread does next finds the page with the value and its region without the pages of the value before
        (string? Route, string? Region, string? Page) next = default;
        dispatcher.AfterNextFunction = () =>
        {
            next = (host.Root.ActualRoute.ToPath(), region.Route.ToPath(), region.NavigatedName);
            return Task.CompletedTask;
        };
        dispatcher.HasThreadAccess = false;

        var response = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Report/2")).AsTask().WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsTrue(response.Success, "Expected the page of the value to be shown.");
        Assert.AreEqual(("Form/Report/2", "Form/Report/2", null), next, "Expected nothing to come between the value and the emptying.");
    }

    [TestMethod]
    public async Task A_page_must_keep_its_value_when_what_it_shows_for_the_value_cannot_be_emptied_for_another_one()
    {
        var (host, region) = await OpenReport(canClear: false);
        using var _ = host;

        var refused = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Report/2"));
        var page = SelectorOf(host).Route.ToPath();
        await region.NavigateRouteAsync(this, "Details");

        Assert.IsFalse(refused.Success, "Expected the region that cannot be emptied to refuse the value.");
        Assert.AreEqual("Form/Report/1", page, "Expected the page to keep the value whose pages stay.");
        Assert.AreEqual("Form/Report/1/Details", host.Root.ActualRoute.ToPath(), "Expected the page below for the value that stays.");
    }

    [TestMethod]
    public async Task A_page_that_refused_another_value_must_be_shown_as_it_was_when_the_user_selects_it_again()
    {
        var (host, _) = await OpenReport(canClear: false);
        using var _ = host;
        await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Report/2"));
        await SelectorOf(host).SelectByUserAsync("Mechanical");

        var response = await SelectorOf(host).SelectByUserAsync("Report");

        Assert.IsTrue(response.Success, "Expected the page to be shown.");
        Assert.AreEqual("Form/Report/1/Details", host.Root.ActualRoute.ToPath(), "Expected the page with the value that it kept.");
    }

    [TestMethod]
    public async Task An_item_whose_hidden_page_refuses_another_value_must_not_be_selected()
    {
        var (host, _) = await OpenHiddenReport(canClear: false);
        using var _ = host;

        var refused = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Report/2"));

        Assert.IsFalse(refused.Success, "Expected the region that cannot be emptied to refuse the value.");
        Assert.AreEqual("Mechanical", SelectorOf(host).Selected, "Expected the selected item to stay.");
        Assert.AreEqual("Form/Mechanical", host.Root.ActualRoute.ToPath(), "Expected the page of the selected item to stay.");
    }

    [TestMethod]
    public async Task A_region_that_shows_no_page_must_lose_the_optional_value_that_a_route_to_its_hidden_page_leaves_out()
    {
        using var host = CreateReportHost(isReportValueOptional: true);
        await host.Root.NavigateRouteAsync(this, "Form/Report/1");
        var region = SelectorOf(host).ChildNavigator!;
        await SelectorOf(host).SelectByUserAsync("Mechanical");

        var response = await SelectAsync(SelectorOf(host), "Report");

        Assert.IsTrue(response.Success, "Expected the page to be shown.");
        Assert.AreEqual("Form/Report", region.Route.ToPath(), "Expected the region to follow the page without the value.");
        Assert.AreEqual("Form/Report", host.Root.ActualRoute.ToPath(), "Expected the page without the value.");
    }

    [TestMethod]
    public async Task A_page_that_another_thread_has_just_shown_must_go_with_the_value_that_it_was_shown_for()
    {
        using var host = CreateReportHost(isReportValueOptional: false);
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, "Form/Report/1");
        var selector = SelectorOf(host);
        var region = (FakeNavigator)selector.ChildNavigator!;
        var dispatcher = host.Services.GetRequiredService<ImmediateDispatcher>();
        // The page around gets another value right after the thread of the user interface has shown the page Details
        NavigationResponse? newer = null;
        dispatcher.AfterNextFunction = async () => newer = await selector.NavigateRouteAsync(selector, "Report/2");
        dispatcher.HasThreadAccess = false;

        var response = await region.NavigateRouteAsync(region, "Details").AsTask().WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation for the value before to be given up.");
        Assert.IsTrue(newer!.Success, "Expected the page of the newer value to be shown.");
        Assert.AreEqual("Form/Report/2", host.Root.ActualRoute.ToPath(), "Expected no page of the value before in the route of the newer one.");
        Assert.IsNull(region.NavigatedName, "Expected the page of the value before to be gone from the region.");
    }

    [TestMethod]
    public async Task A_page_that_is_created_while_the_page_around_gets_another_value_must_not_be_recorded_for_that_value()
    {
        using var host = CreateReportHost(isReportValueOptional: false);
        host.Plan.CanClear = _ => true;
        await host.Root.NavigateRouteAsync(this, "Form/Report/1");
        var selector = SelectorOf(host);
        var region = (FakeNavigator)selector.ChildNavigator!;
        var creation = new TaskCompletionSource();
        host.Plan.Hold = (navigator, _) => navigator == region ? creation.Task : null;
        var creating = region.NavigateRouteAsync(region, "Details").AsTask();
        var newer = await selector.NavigateRouteAsync(selector, "Report/2");

        creation.SetResult();
        var response = await creating;

        Assert.IsTrue(newer.Success, "Expected the page of the newer value to be shown.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation for the value before to be given up.");
        Assert.AreEqual("Form/Report/2", host.Root.ActualRoute.ToPath(), "Expected no page of the value before in the route of the newer one.");
    }

    [TestMethod]
    public async Task A_page_that_is_created_while_a_selector_hides_the_page_around_must_be_recorded_for_the_page_around()
    {
        using var host = CreateHost();
        host.Plan.ChildNavigatorType = segment => segment.Name switch
        {
            "Form" => typeof(FakeSelectorNavigator),
            "Physical" => typeof(FakeNavigator),
            _ => null
        };
        await host.Root.NavigateRouteAsync(this, "Form/Physical/Owned");
        var region = (FakeNavigator)SelectorOf(host).ChildNavigator!;
        var creation = new TaskCompletionSource();
        host.Plan.Hold = (navigator, _) => navigator == region ? creation.Task : null;
        var creating = region.NavigateRouteAsync(region, "Leased").AsTask();
        await SelectAsync(SelectorOf(host), "Mechanical");

        creation.SetResult();
        var response = await creating;
        await SelectAsync(SelectorOf(host), "Physical");

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation whose page was hidden to be given up.");
        Assert.AreEqual("Leased", region.NavigatedName, "Expected the region to have the page that was created.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.ActualRoute.ToPath(), "Expected the route to name the page that the region has.");
    }

    [TestMethod]
    public async Task A_navigation_that_waits_for_the_thread_must_close_a_dialog_that_is_opened_over_its_region_meanwhile()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Login");
        var dispatcher = host.Services.GetRequiredService<ImmediateDispatcher>();
        var queue = new TaskCompletionSource();
        // The thread of the user interface is busy when the navigation from another thread wants to show its page
        dispatcher.HasThreadAccess = false;
        host.Status.NavigationStarted += Hold;
        var waiting = host.Root.NavigateRouteAsync(this, "Form/Mechanical").AsTask();
        dispatcher.HasThreadAccess = true;
        await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Login/!Help"));
        var dialog = Assert.IsInstanceOfType<FakeDialogNavigator>(host.Root.ChildNavigator, "Expected the dialog over the page.");

        queue.SetResult();
        var response = await waiting.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsTrue(response.Success, "Expected the page to be shown.");
        Assert.IsFalse(dialog.IsOpen, "Expected the dialog not to stay over another page.");
        Assert.AreEqual("Form/Mechanical", host.Root.ActualRoute.ToPath(), "Expected the page without the dialog.");

        void Hold(object? sender, Routing.Route route)
        {
            host.Status.NavigationStarted -= Hold;
            dispatcher.HoldNextAction = queue.Task;
        }
    }

    [TestMethod]
    public async Task A_navigation_that_waits_for_the_thread_must_not_give_up_the_navigation_inside_the_page_that_stays()
    {
        var rules = new TaskCompletionSource<bool>();
        using var host = CreateHost(rules: new GatedAuthorizationService(asked => asked.ToPath().EndsWith("Leased") ? rules.Task : null));
        await host.Root.NavigateRouteAsync(this, "Form/Physical/Owned");
        var selector = SelectorOf(host);
        var inner = selector.ChildNavigator!.NavigateRouteAsync(this, "Leased").AsTask();
        var dispatcher = host.Services.GetRequiredService<ImmediateDispatcher>();
        var queue = new TaskCompletionSource();
        dispatcher.HasThreadAccess = false;
        host.Status.NavigationStarted += Hold;
        // The item is selected already, so its page stays with everything inside it
        var waiting = SelectAsync(selector, "Physical").AsTask();
        dispatcher.HasThreadAccess = true;

        rules.SetResult(true);
        var response = await inner.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);
        queue.SetResult();
        await waiting.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsTrue(response.Success, "Expected the page inside the item to be shown.");
        Assert.AreEqual("Form/Physical/Leased", host.Root.ActualRoute.ToPath(), "Expected the page inside the item to stay.");

        void Hold(object? sender, Routing.Route route)
        {
            host.Status.NavigationStarted -= Hold;
            dispatcher.HoldNextAction = queue.Task;
        }
    }

    /// <summary>Keeps its page by the name of the segment, as the content navigator of a navigation view does.</summary>
    private sealed class KeepingNavigator(IServiceProvider serviceProvider) : FakeNavigator(serviceProvider)
    {
        internal override bool KeepsContent(NavigationRequest request) => NavigatedName == request.NameSegment.Name;
    }

    [TestMethod]
    public async Task A_page_in_a_hidden_page_that_waits_for_its_entity_must_be_given_up_when_a_page_without_a_region_replaces_the_pages_around_it()
    {
        var answer = new TaskCompletionSource<Building>();
        var (host, building) = await OpenHiddenBuildingAsync(new BuildingServer { Answer = _ => answer.Task });
        using var _ = host;
        var navigating = building.NavigateRouteAsync(this, "Menu").AsTask();
        host.Plan.ChildNavigatorType = _ => null;

        await host.Root.NavigateRouteAsync(this, "Form");

        var response = await navigating.WaitAsync(TimeSpan.FromSeconds(5), TestContext.CancellationToken);
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected nobody to wait for the building of a page that is gone.");
    }

    [TestMethod]
    public async Task A_replaced_navigation_must_not_go_on_before_the_newer_page_has_its_route()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        host.Plan.Loading = segment => segment.Name == TestRoutes.Login ? new TaskCompletionSource().Task : null;
        string? seen = null;
        host.Status.NavigationFinished += (_, response) =>
        {
            if (response is NavigationSupersededResponse) seen = $"{host.Root.NavigatedName} {host.Root.Route.ToPath()}";
        };
        var older = host.Root.NavigateRouteAsync(this, "Login").AsTask();

        await host.Root.NavigateRouteAsync(this, "Building/b2/Menu");
        await older;

        Assert.AreEqual("Building Building/b2", seen, "Expected the page and its route to change together.");
    }

    [TestMethod]
    public async Task A_navigation_that_follows_a_replaced_one_must_not_come_between_a_page_and_its_route()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Login");
        // The view of the first building is still loading when the second building replaces it
        var views = new Queue<Task?>([new TaskCompletionSource().Task]);
        host.Plan.Loading = segment => segment.Name == TestRoutes.Building && views.TryDequeue(out var loading) ? loading : null;

        async Task OpenBuildingOrLoginAsync()
        {
            var response = await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
            if (!response.Success) await host.Root.NavigateRouteAsync(this, "Login");
        }

        var older = OpenBuildingOrLoginAsync();
        await host.Root.NavigateRouteAsync(this, "Building/b2/Menu");
        await older;

        Assert.AreEqual("Login", host.Root.NavigatedName, "Expected the page that was shown last.");
        Assert.AreEqual("Login", host.Root.ActualRoute.ToPath(), "Expected the route of the page that is on the screen.");
    }

    [TestMethod]
    public async Task A_route_without_the_value_of_a_page_that_is_kept_by_its_name_must_keep_the_value()
    {
        using var host = NavigationTestHost.Create(
            (views, _, routes) =>
            {
                views.Register(new ViewMap<PageView>());
                routes.Register((v, _) => [
                    new NameSegment("Form", v[typeof(PageView)], nested: [
                        new NameSegment("Report", v[typeof(PageView)], new DataSegment("ReportId", null, true, new NameSegment("Details", v[typeof(PageView)])))
                    ])
                ]);
            },
            services => services.AddScoped<KeepingNavigator>());
        host.Plan.ChildNavigatorType = segment => segment.Name switch
        {
            "Form" => typeof(KeepingNavigator),
            "Report" => typeof(FakeNavigator),
            _ => null
        };
        host.Plan.Intercept = (navigator, request) => navigator is KeepingNavigator ? SkipShownPage(navigator, request) : null;
        await host.Root.NavigateRouteAsync(this, "Form/Report/1/Details");
        var form = host.Root.ChildNavigator!;
        var report = form.ChildNavigator!;

        // A route made from the segment alone gives no value
        await form.NavigateRouteAsync(this, Routing.Route.Empty.Add(report.Region.Segment));
        var response = await report.NavigateRouteAsync(this, "Details");

        Assert.IsTrue(response.Success, "Expected the region inside the page to go on with the value of the page.");
        Assert.AreEqual("Form/Report/1", form.Route.ToPath(), "Expected the page that stays to keep its value.");
    }

    [TestMethod]
    public async Task A_navigation_in_a_hidden_page_that_waits_for_an_entity_must_not_hold_back_the_page_that_replaces_the_page_around()
    {
        var answer = new TaskCompletionSource<Building>();
        using var host = NavigationTestHost.Create(
            (views, data, routes) =>
            {
                views.Register(new ViewMap<PageView>());
                data.Register<BuildingMap>();
                routes.Register((v, d) => [
                    new NameSegment("Login", v[typeof(PageView)]),
                    new NameSegment("Form", v[typeof(PageView)], nested: [
                        new NameSegment("Mechanical"),
                        new NameSegment(
                            TestRoutes.Building,
                            v[typeof(PageView)],
                            new DataSegment(TestRoutes.BuildingData, d[typeof(Building)], true, new NameSegment("Menu", v[typeof(PageView)])))
                    ])
                ]);
            },
            services => services.AddSingleton(new BuildingServer { Answer = _ => answer.Task }));
        host.Plan.ChildNavigatorType = segment => segment.Name switch
        {
            "Form" => typeof(FakeSelectorNavigator),
            TestRoutes.Building => typeof(FakeNavigator),
            _ => null
        };
        await host.Root.NavigateRouteAsync(this, "Form");
        await SelectorOf(host).NavigateRouteAsync(this, "Building/b1");
        var building = SelectorOf(host).ChildNavigator!;
        await SelectorOf(host).SelectByUserAsync("Mechanical");
        // Goes on in the hidden page, where it waits for the building
        var pending = building.NavigateRouteAsync(this, "Menu").AsTask();

        await host.Root.NavigateRouteAsync(this, "Login");

        Assert.AreEqual("Login", host.Root.Journal.Current!.Path, "Expected the newer page to be recorded without a wait for the entity.");
        var response = await pending.WaitAsync(TimeSpan.FromSeconds(5), TestContext.CancellationToken);
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation in the page that is gone to be given up.");
    }

    [TestMethod]
    public async Task A_dialog_that_cannot_be_created_must_not_end_the_wait_for_the_region_of_the_page()
    {
        using var host = CreateHost();
        host.Plan.AttachesLate = segment => segment.Name == "Physical";
        var pending = host.Root.NavigateRouteAsync(this, "Form/Physical/Leased").AsTask();
        host.Plan.DialogContent = _ => throw new InvalidOperationException("The dialog cannot be created.");

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(async () => await SelectorOf(host).NavigateRouteAsync(this, "!Note"), "Expected the dialog to fail.");
        await Task.WhenAny(pending, Task.Delay(500, TestContext.CancellationToken));
        var isWaiting = !pending.IsCompleted;
        SelectorOf(host).AttachRegion("Physical");
        var response = await pending.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

        Assert.IsTrue(isWaiting, "Expected the navigation to go on waiting for the region.");
        Assert.IsTrue(response.Success, "Expected the rest of the route in the region.");
    }

    [TestMethod]
    public async Task A_selected_item_without_default_pages_must_not_wait_for_the_region_of_its_page()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Physical/Owned");
        host.Plan.AttachesLate = segment => segment.Name == "Leased";
        var physical = (FakeSelectorNavigator)SelectorOf(host).ChildNavigator!;

        var pending = physical.SelectByUserAsync("Leased").AsTask();
        var isWaiting = !pending.IsCompleted;
        ((FakeSelectorNavigator)physical.AttachRegion("Leased")).RestoreSelection("Contract");
        var response = await pending;

        Assert.IsFalse(isWaiting, "Expected no wait, as the page of an item without default pages can have no region.");
        Assert.AreEqual("Form/Physical/Leased", response.Route.ToPath(), "Expected the selection to answer with the item.");
        Assert.AreEqual("Form/Physical/Leased/Contract", host.Root.ActualRoute.ToPath(), "Expected the page that the region shows in the route of the window.");
    }

    [TestMethod]
    public async Task A_move_to_a_page_must_empty_what_the_control_of_a_region_that_comes_after_the_move_restores()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form");
        await SelectAsync(SelectorOf(host), "Physical");
        await SelectorOf(host).NavigateRouteAsync(this, "Physical/Leased");
        await SelectorOf(host).NavigateRouteAsync(this, "Digital/Website");
        // The page is unloaded while it is hidden, and is laid out again only after its item was selected
        SelectorOf(host).DetachRegion("Physical");
        host.Plan.AttachesLate = segment => segment.Name == "Physical";

        var response = await host.Root.GoAsync(this, -2);
        ((FakeSelectorNavigator)SelectorOf(host).AttachRegion("Physical")).RestoreSelection("Leased");

        Assert.IsTrue(response.Success, "Expected the page of the entry to be shown.");
        Assert.AreEqual(host.Root.Journal.Current!.Path, host.Root.ActualRoute.ToPath(), "Expected the screen to match the entry of the history.");
    }

    [TestMethod]
    public async Task A_region_that_a_page_attaches_before_it_has_its_value_must_have_what_its_control_shows_in_the_route_of_the_value()
    {
        using var host = CreateReportHost(isReportValueOptional: false);
        await host.Root.NavigateRouteAsync(this, "Form/Mechanical");
        // The page of the item is laid out while it is hidden, and no value was shown in it yet
        RestoreShown(SelectorOf(host).AttachRegion("Report"), "Details");

        await SelectorOf(host).NavigateRouteAsync(this, "Report/1");

        Assert.AreEqual("Form/Report/1/Details", host.Root.ActualRoute.ToPath(), "Expected the item that the control of the region shows already.");
    }

    [TestMethod]
    public async Task Going_back_to_the_entry_of_a_dialog_must_keep_the_dialog_that_the_page_opened_while_it_was_hidden()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Physical/Leased");
        var physical = SelectorOf(host).ChildNavigator!;
        await physical.NavigateRouteAsync(this, "!Edit");
        await SelectorOf(host).SelectByUserAsync("Mechanical");
        await physical.NavigateRouteAsync(this, "!Edit");
        var dialog = Assert.IsInstanceOfType<FakeDialogNavigator>(physical.LeafNavigator, "Expected the dialog over the hidden page.");

        var response = await host.Root.GoBackAsync(this);

        Assert.IsTrue(response.Success, "Expected the page and the dialog of the entry to be shown.");
        Assert.AreEqual("Form/Physical/Leased/!Edit", host.Root.ActualRoute.ToPath(), "Expected what the entry has.");
        Assert.IsTrue(dialog.IsOpen, "Expected the dialog that the entry has to stay open.");
    }

    [TestMethod]
    public async Task A_page_below_a_value_must_wait_for_its_entity_also_when_the_page_of_the_value_is_navigated_to_again()
    {
        var answer = new TaskCompletionSource<Building>();
        var (host, building) = await OpenHiddenBuildingAsync(new BuildingServer { Answer = _ => answer.Task });
        using var _ = host;
        var thread = new QueuedSynchronizationContext();
        Task<NavigationResponse>? first = null;
        Task<NavigationResponse>? again = null;

        thread.Run(() => first = SelectorOf(host).NavigateRouteAsync(this, "Building/b1/Menu").AsTask());
        // The page of the building is shown already, so this one changes nothing
        thread.Run(() => again = SelectorOf(host).NavigateRouteAsync(this, "Building/b1").AsTask());
        while (thread.TryRunNext(TimeSpan.FromMilliseconds(200), TestContext.CancellationToken)) { }
        var created = building.Requests.Count;
        answer.SetResult(new Building("b1", "Hall"));
        while (thread.TryRunNext(TimeSpan.FromMilliseconds(200), TestContext.CancellationToken)) { }
        await Task.WhenAll(first!, again!);

        Assert.AreEqual(0, created, "Expected no page below the building before the building is loaded.");
    }

    [TestMethod]
    public async Task A_replaced_navigation_that_closed_a_dialog_must_not_put_its_page_into_the_history()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu/!AddAsset");
        host.Plan.Loading = segment => segment.Name == TestRoutes.Login ? new TaskCompletionSource().Task : null;

        // Closes the dialog, and is replaced while its view loads
        var older = host.Root.NavigateRouteAsync(this, "Login").AsTask();
        await host.Root.NavigateRouteAsync(this, "Building/b2/Assets");
        await older;

        Assert.DoesNotContain(entry => entry.Path == "Login", host.Root.Journal.Entries, "Expected no entry for the page that was replaced before it loaded.");
    }

    [TestMethod]
    public async Task A_page_that_loads_inside_a_tab_that_is_left_must_not_hold_back_the_history_of_the_next_tab()
    {
        using var host = CreateHost();
        host.Plan.ChildNavigatorType = segment => segment.Name switch
        {
            "Form" => typeof(FakeSelectorNavigator),
            "Physical" => typeof(FakeNavigator),
            _ => null
        };
        await host.Root.NavigateRouteAsync(this, "Form/Physical/Owned");
        var region = SelectorOf(host).ChildNavigator!;
        // The view of a page in a hidden tab is not laid out, so it does not load
        host.Plan.Loading = segment => segment.Name == "Leased" ? new TaskCompletionSource().Task : null;
        _ = region.NavigateRouteAsync(this, "Leased").AsTask();

        await SelectorOf(host).SelectByUserAsync("Mechanical");

        Assert.AreEqual("Form/Mechanical", host.Root.Journal.Current!.Path, "Expected the page that the user sees to be recorded.");
    }

    [TestMethod]
    public async Task A_new_route_to_a_dialog_must_keep_what_a_page_shows_since_the_selector_showed_it_again()
    {
        using var host = CreateHost();
        await host.Root.NavigateRouteAsync(this, "Form/Physical/Leased");
        await SelectorOf(host).SelectByUserAsync("Mechanical");
        await SelectorOf(host).SelectByUserAsync("Physical");
        // Opened after the selector showed the page again
        await SelectorOf(host).NavigateRouteAsync(this, "Physical/Leased/Contract");

        await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Form/Physical/Leased/!Edit"));

        Assert.AreEqual("Form/Physical/Leased/Contract/!Edit", host.Root.ActualRoute.ToPath(), "Expected the dialog over what the user opened, as without the change of the tab.");
    }

    [TestMethod]
    public async Task A_route_to_another_page_must_close_a_dialog_that_a_hidden_page_opened()
    {
        var (host, _, dialog) = await OpenDialogInHiddenPhysicalAsync();
        using var _ = host;

        var response = await host.Root.NavigateRouteAsync(this, "/Login");

        Assert.IsTrue(response.Success, "Expected the page to be shown.");
        Assert.IsFalse(dialog.IsOpen, "Expected no dialog of a page that is gone to stay on the screen.");
    }
}
