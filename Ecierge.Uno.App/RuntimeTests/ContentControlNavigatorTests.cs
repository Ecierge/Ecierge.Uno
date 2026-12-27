namespace Ecierge.Uno.App.RuntimeTests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Ecierge.Uno.App.Presentation;
using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Navigators;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using global::Uno.Toolkit.UI;
using global::Uno.UI.RuntimeTests;

/// <summary>
/// A navigator that shows its pages in a content control: the route that it keeps and the name of the segment that it
/// writes on the control.
/// </summary>
[TestClass]
[RunsOnUIThread]
public sealed class ContentControlNavigatorTests
{
    [TestMethod]
    public async Task Going_back_while_a_page_waits_to_be_named_on_the_control_must_keep_the_route_and_the_name_of_the_page_of_the_move()
    {
        var (root, navigator, dispatcher) = await CreateRootAsync();
        await navigator.NavigateRouteAsync(this, "PageContentControl/a");
        await navigator.NavigateRouteAsync(this, "PageContentControl/b");
        var queue = new TaskCompletionSource();
        // The page waits for the thread of the user interface to be named, as when its navigation goes on on another
        // thread
        dispatcher.HoldNextAction = queue.Task;
        var pending = navigator.NavigateRouteAsync(this, "Second/c").AsTask();

        var back = await navigator.GoBackAsync(this);
        queue.SetResult();
        var response = await pending;

        Assert.IsTrue(back.Success, "Expected the previous page to be shown.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation that was left to be given up.");
        Assert.IsInstanceOfType<PageContentControlPage>(root.Content, "Expected the page of the move to be shown.");
        Assert.AreEqual("PageContentControl/a", navigator.ActualRoute.ToPath(), "Expected the route of the page that is shown.");
        Assert.AreEqual("PageContentControl", root.GetNestedSegmentName(), "Expected the name of the segment of the page that is shown.");
    }

    [TestMethod]
    public async Task A_page_that_waits_to_be_named_on_the_control_must_not_name_the_page_that_replaced_it()
    {
        var (root, navigator, dispatcher) = await CreateRootAsync();
        await navigator.NavigateRouteAsync(this, "PageContentControl/a");
        var queue = new TaskCompletionSource();
        dispatcher.HoldNextAction = queue.Task;
        var replaced = navigator.NavigateRouteAsync(this, "Second/c").AsTask();

        var shown = await navigator.NavigateRouteAsync(this, "PageContentControl/b");
        queue.SetResult();
        var response = await replaced;

        Assert.IsTrue(shown.Success, "Expected the newer page to be shown.");
        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation whose page was replaced to be given up.");
        Assert.IsInstanceOfType<PageContentControlPage>(root.Content, "Expected the newer page to stay.");
        Assert.AreEqual("PageContentControl/b", navigator.ActualRoute.ToPath(), "Expected the route of the page that is shown.");
        Assert.AreEqual("PageContentControl", root.GetNestedSegmentName(), "Expected the name of the segment of the page that is shown.");
    }

    [TestMethod]
    public async Task A_page_that_another_one_replaces_before_it_is_loaded_must_not_hold_the_history()
    {
        var (root, navigator, _) = await CreateRootAsync();
        await navigator.NavigateRouteAsync(this, "PageContentControl/a");
        var replaced = navigator.NavigateRouteAsync(this, "Second/c").AsTask();
        Assert.IsFalse(replaced.IsCompleted, "Expected the navigation to wait until its view is loaded.");

        await navigator.NavigateRouteAsync(this, "PageContentControl/b");
        var response = await replaced.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.IsInstanceOfType<NavigationSupersededResponse>(response, "Expected the navigation whose view was taken out to be given up.");
        Assert.IsInstanceOfType<PageContentControlPage>(root.Content, "Expected the newer page to be shown.");
        Assert.AreEqual(
            "PageContentControl/a, PageContentControl/b",
            string.Join(", ", navigator.Journal.Entries.Select(entry => entry.Path)),
            "Expected the page that is shown to be recorded.");
    }

    [TestMethod]
    public async Task A_view_that_was_never_loaded_must_dispose_its_view_model_when_the_navigation_takes_it_out()
    {
        var models = new List<DisposableModel>();
        using var services = CreatePageServices(models);
        // The control is not in the window, so the view that it gets is never loaded, and never unloaded either
        var control = new ContentControl();
        var navigator = CreateRoot(services, control, typeof(QuickContentControlNavigator));

        var response = await navigator.NavigateRouteAsync(this, "Page");

        Assert.IsFalse(response.Success, "Expected the navigation to fail, as the view was not loaded.");
        Assert.IsNull(control.Content, "Expected the view that was not loaded to be taken out.");
        Assert.IsTrue(Assert.ContainsSingle(models).IsDisposed, "Expected the view model of the view that was taken out to be disposed: a view that was never loaded raises no Unloaded.");
    }

    [TestMethod]
    [DataRow(true, DisplayName = "The control is in the window")]
    [DataRow(false, DisplayName = "The control is not in the window")]
    public async Task A_view_that_another_one_replaces_before_it_is_loaded_must_dispose_its_view_model(bool isInWindow)
    {
        var models = new List<DisposableModel>();
        using var services = CreatePageServices(models);
        var control = new ContentControl();
        if (isInWindow) await UIHelper.Load(control);
        var navigator = CreateRoot(services, control, typeof(QuickContentControlNavigator));

        var replaced = navigator.NavigateRouteAsync(this, "Page").AsTask();
        Assert.IsInstanceOfType<Grid>(control.Content, "Expected the first page to be in the control, not loaded yet.");
        await navigator.NavigateRouteAsync(this, "Other");
        await replaced;

        Assert.IsTrue(Assert.ContainsSingle(models).IsDisposed, "Expected the view model of the view that was replaced to be disposed: a view that was never loaded raises no Unloaded.");
    }

    [TestMethod]
    public async Task A_navigation_view_must_not_select_the_item_of_a_page_whose_view_was_not_loaded()
    {
        using var services = CreatePageServices([]);
        var item = new NavigationViewItem { Content = "Page" };
        global::Ecierge.Uno.Navigation.Route.SetSegmentName(item, "Page");
        // At the top the items are shown at once, so the navigator finds the item of its page
        var view = new NavigationView { PaneDisplayMode = NavigationViewPaneDisplayMode.Top, MenuItems = { item } };
        global::Ecierge.Uno.Navigation.NavigationRegion.SetNavigatorType(view, typeof(NeverLoadedNavigationViewContentNavigator));
        await UIHelper.Load(view);
        // The navigator of a navigation view reads its control when it is created
        var navigator = TestRootRegion.Attach(view, services, services.GetRequiredService<IRouteRegistry>().RootSegment).Navigator;
        var ends = 0;
        services.GetRequiredService<INavigationStatus>().NavigationFinished += (_, _) => ends++;

        var response = await navigator.NavigateRouteAsync(this, "Page");
        await UIHelper.WaitForIdle();

        Assert.IsNotNull(view.ContainerFromMenuItem(item), "Expected the item to be shown, so that the navigator can find it.");
        Assert.AreEqual(1, ends, "Expected the end of the navigation to be told, which is when the navigator selects the item of its page.");
        Assert.IsFalse(response.Success, "Expected the navigation to fail, as the view was not loaded.");
        Assert.IsNull(view.Content, "Expected the view that was not loaded to be taken out.");
        Assert.IsNull(view.SelectedItem, "Expected no item to be selected for the page that is not shown.");
    }

    [TestMethod]
    public Task A_page_must_load_in_a_loading_view_that_has_no_source_yet()
     => AssertPageLoadsWithoutSourceAsync(new LoadingView());

    [TestMethod]
    public Task A_page_must_load_in_an_extended_splash_screen_that_has_no_source_yet()
     => AssertPageLoadsWithoutSourceAsync(new ExtendedSplashScreen());

    /// <summary>
    /// The window opens the first page before it gives the loading view of the shell its source, and the navigator waits
    /// until the page is loaded. The content of a loading view that does not load while the view is loading would leave
    /// the application empty, and so it would when the source is only released at the end of a slow start of the host.
    /// </summary>
    private async Task AssertPageLoadsWithoutSourceAsync(LoadingView loading)
    {
        using var services = CreatePageServices([]);
        await UIHelper.Load(loading);
        var navigator = CreateRoot(services, loading, typeof(ContentControlNavigator));

        var response = await navigator.NavigateRouteAsync(this, "Page");

        Assert.IsNull(loading.Source, "Expected the loading view not to have its source yet.");
        Assert.IsTrue(response.Success, "Expected the page to load while the loading view has no source.");
        Assert.IsTrue((loading.Content as FrameworkElement)?.IsLoaded ?? false, "Expected the view of the page to be loaded.");
    }

    /// <summary>
    /// A view model that tells whether it was disposed.
    /// </summary>
    private sealed class DisposableModel : IDisposable
    {
        public DisposableModel(List<DisposableModel> models) => models.Add(this);

        public bool IsDisposed { get; private set; }

        public void Dispose() => IsDisposed = true;
    }

    /// <summary>
    /// Waits for the view for a short time, so that a test of a view that is not loaded ends soon.
    /// </summary>
    private sealed class QuickContentControlNavigator(IServiceProvider serviceProvider) : ContentControlNavigator(serviceProvider)
    {
        protected override TimeSpan VisualTreeTimeout => TimeSpan.FromMilliseconds(300);
    }

    /// <summary>
    /// Waits for a control that is never in the window, as for a view that the platform did not load, for a short time.
    /// </summary>
    private sealed class NeverLoadedNavigationViewContentNavigator(IServiceProvider serviceProvider)
        : NavigationViewContentNavigator(serviceProvider)
    {
        private readonly Border outside = new();

        protected override FrameworkElement? WaitForVisualTreeTarget => outside;

        protected override TimeSpan VisualTreeTimeout => TimeSpan.FromMilliseconds(300);
    }

    /// <summary>
    /// Creates the services of an application with the page Page, whose view model tells whether it was disposed, and the
    /// page Other, which has none.
    /// </summary>
    private static ServiceProvider CreatePageServices(List<DisposableModel> models)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        // Without a rule that allows them, all routes are refused
        services.AddSingleton<IAuthorizationService, DemoAuthorizationService>();
        services.AddSingleton(models);
        services.AddScoped<QuickContentControlNavigator>();
        services.AddScoped<NeverLoadedNavigationViewContentNavigator>();
        services.AddNavigation(routeBuilder: (views, _, routes) =>
        {
            views.Register(new ViewMap<Grid, DisposableModel>(), new ViewMap<Border>());
            routes.Register((v, _) => [new NameSegment("Page", v[typeof(Grid)]), new NameSegment("Other", v[typeof(Border)])]);
        });
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Creates a root region in the control with its own services, outside of the navigation of the window.
    /// </summary>
    private static Navigator CreateRoot(ServiceProvider services, ContentControl control, Type navigatorType)
    {
        var scope = NavigationScope.CreateRoot(
            services.CreateScope(),
            new DispatcherQueueNavigationDispatcher(control.DispatcherQueue),
            services.GetRequiredService<IRouteRegistry>().RootSegment,
            navigatorType
        );
        scope.Region.Target = control;
        return scope.Region.Navigator;
    }

    private sealed record TestRoot(ContentControl Control, Navigator Navigator, HeldNavigationDispatcher Dispatcher);

    /// <summary>
    /// Creates a root region in a content control, with the routes of the sample app and a dispatcher that can hold an
    /// action back.
    /// </summary>
    private static async Task<TestRoot> CreateRootAsync()
    {
        var control = new ContentControl();
        await UIHelper.Load(control);

        var services = ((App)Application.Current).Host?.Services
            ?? throw new InvalidOperationException("The host of the app is not built.");
        var dispatcher = new HeldNavigationDispatcher(new DispatcherQueueNavigationDispatcher(control.DispatcherQueue));
        var scope = NavigationScope.CreateRoot(
            services.CreateScope(),
            dispatcher,
            services.GetRequiredService<IRouteRegistry>().RootSegment,
            typeof(ContentControlNavigator)
        );
        scope.Region.Target = control;
        return new TestRoot(control, scope.Region.Navigator, dispatcher);
    }

    /// <summary>
    /// The dispatcher of the window, which can make the next action wait, like work that waits in the queue while the
    /// thread of the user interface does something else.
    /// </summary>
    private sealed class HeldNavigationDispatcher(INavigationDispatcher inner) : INavigationDispatcher
    {
        /// <summary>
        /// Gets or sets a task that the next action waits for.
        /// </summary>
        public Task? HoldNextAction { get; set; }

        public bool HasThreadAccess => inner.HasThreadAccess;

        public bool TryEnqueue(DispatcherQueuePriority priority, Action action) => inner.TryEnqueue(priority, action);

        public ValueTask EnqueueAsync(Action action, DispatcherQueuePriority priority = DispatcherQueuePriority.Normal)
         => TakeHold() is { } hold
            ? new(RunAfter(hold, () => inner.EnqueueAsync(action, priority)))
            : inner.EnqueueAsync(action, priority);

        public ValueTask<T> EnqueueAsync<T>(Func<T> function, DispatcherQueuePriority priority = DispatcherQueuePriority.Normal)
         => TakeHold() is { } hold
            ? new(RunAfter(hold, () => inner.EnqueueAsync(function, priority)))
            : inner.EnqueueAsync(function, priority);

        public ValueTask EnqueueAsync(Func<ValueTask> function, DispatcherQueuePriority priority = DispatcherQueuePriority.Normal)
         => inner.EnqueueAsync(function, priority);

        public ValueTask<T> EnqueueAsync<T>(
            Func<ValueTask<T>> function,
            DispatcherQueuePriority priority = DispatcherQueuePriority.Normal
        )
         => inner.EnqueueAsync(function, priority);

        private Task? TakeHold()
        {
            var hold = HoldNextAction;
            HoldNextAction = null;
            return hold;
        }

        private static async Task RunAfter(Task hold, Func<ValueTask> action)
        {
            await hold;
            await action();
        }

        private static async Task<T> RunAfter<T>(Task hold, Func<ValueTask<T>> function)
        {
            await hold;
            return await function();
        }
    }
}
