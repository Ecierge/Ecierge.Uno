namespace Ecierge.Uno.App.RuntimeTests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Ecierge.Uno.App.Models;
using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Controls;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using global::Uno.UI.RuntimeTests;

using NavigationProperties = global::Ecierge.Uno.Navigation.Navigation;

/// <summary>
/// The breadcrumb bar in a live tree with the routes of the sample app.
/// </summary>
[TestClass]
[RunsOnUIThread]
public sealed class NavigationBreadcrumbBarTests
{
    private const string NotesRoute = "Second/sunset-tower/Notes";

    [TestMethod]
    public async Task The_bar_must_show_the_title_of_a_page_while_the_navigation_waits_for_its_entity()
    {
        var (navigator, bar, _) = await CreateBarAsync();
        // The test ends the load of the entity itself, so the navigation waits for as long as the test looks at the bar
        var release = new TaskCompletionSource<Entity>();
        var handle = EntityMap.CreateEntity(release.Task, "sunset-tower");
        try
        {
            var navigation = await NavigateUntilEntityLoadingAsync(navigator, this, handle);

            Assert.AreEqual("Second page", TitlesOf(bar), "Expected the title of the page while its entity loads.");

            release.SetResult(new Entity("sunset-tower", "Sunset Tower"));
            await navigation;
            await UIHelper.WaitForIdle();

            Assert.AreEqual("Sunset Tower/Notes", TitlesOf(bar), "Expected the name of the entity once it has loaded.");
        }
        finally
        {
            release.TrySetCanceled();
        }
    }

    [TestMethod]
    public async Task A_bar_that_left_the_tree_must_not_be_kept_by_the_load_of_an_entity_that_has_not_ended()
    {
        var release = new TaskCompletionSource<Entity>();
        var handle = EntityMap.CreateEntity(release.Task, "sunset-tower");
        try
        {
            var (bar, navigation) = await ShowAndRemoveBarAsync(handle);

            var isCollected = await IsCollectedAsync(bar);

            // The load is still pending here, and ends only after the bar was looked for
            release.SetResult(new Entity("sunset-tower", "Sunset Tower"));
            await navigation;
            Assert.IsTrue(isCollected, "Expected the pending load not to keep a bar that left the tree.");
        }
        finally
        {
            release.TrySetCanceled();
        }
    }

    [TestMethod]
    public async Task A_bar_that_was_put_back_into_the_tree_must_follow_the_route()
    {
        var (navigator, bar, panel) = await CreateBarAsync();
        await PutBackTwiceAsync(panel, bar);
        var entity = EntityMap.CreateEntity(new Entity("sunset-tower", "Sunset Tower"));

        await navigator.NavigateRouteAsync(this, NotesRoute, NavigationData.Empty.Add("name", entity));
        await UIHelper.WaitForIdle();

        Assert.AreEqual("Sunset Tower/Notes", TitlesOf(bar), "Expected the breadcrumbs of the page that was opened after the moves.");
    }

    [TestMethod]
    public async Task A_bar_that_was_put_back_into_the_tree_must_follow_the_navigation_once_until_it_is_removed()
    {
        CountingServices? counting = null;
        var (_, bar, panel) = await CreateBarAsync(navigator => new CountedNavigator(counting = new CountingServices(navigator.ServiceProvider)));
        await PutBackTwiceAsync(panel, bar);

        Assert.IsNotNull(counting, "Expected the bar to follow the navigator of the test.");
        Assert.AreEqual(1, counting.Notifier.Listeners, "Expected the bar to follow the routes once.");
        Assert.AreEqual(1, counting.Status.Listeners, "Expected the bar to follow the loads of the entities once.");

        panel.Children.Remove(bar);
        await UIHelper.WaitForIdle();

        Assert.AreEqual(0, counting.Notifier.Listeners, "Expected the services of the application not to keep a bar that left the tree.");
        Assert.AreEqual(0, counting.Status.Listeners, "Expected the status not to keep a bar that left the tree.");
    }

    [TestMethod]
    public Task A_tap_on_the_last_breadcrumb_must_load_the_page_again()
    {
        var pointer = AlwaysShowPasswordRevealButtonBehaviorTests.RequirePointerInput();

        return CheckThatTheLastBreadcrumbLoadsThePageAgainAsync(item =>
        {
            try { pointer.Tap(ButtonOf(item)!); }
            finally { pointer.CleanupPointers(); }
        });
    }

    [TestMethod]
    public Task The_last_breadcrumb_must_load_the_page_again_for_a_screen_reader()
     => CheckThatTheLastBreadcrumbLoadsThePageAgainAsync(item =>
        {
            // A screen reader finds the peer of the item: the button inside the item is hidden from it
            var peer = FrameworkElementAutomationPeer.CreatePeerForElement(item);

            Assert.IsTrue(peer.IsControlElement(), "Expected a screen reader to find the last breadcrumb.");
            Assert.IsInstanceOfType<IInvokeProvider>(peer.GetPattern(PatternInterface.Invoke), "Expected a screen reader to be able to invoke the last breadcrumb.").Invoke();
        });

    private async Task CheckThatTheLastBreadcrumbLoadsThePageAgainAsync(Action<BreadcrumbBarItem> click)
    {
        var (navigator, bar, _) = await CreateBarAsync();
        var entity = EntityMap.CreateEntity(new Entity("sunset-tower", "Sunset Tower"));
        await navigator.NavigateRouteAsync(this, NotesRoute, NavigationData.Empty.Add("name", entity));
        await UIHelper.WaitForIdle();
        var reloads = 0;
        void OnChanged(object? sender, EventArgs args) => reloads++;
        entity.Changed += OnChanged;
        try
        {
            var item = await LoadedItemOfAsync(bar, "Notes");

            click(item);
            await UIHelper.WaitForIdle();

            Assert.AreEqual(1, reloads, "Expected the page to load its entity again, once.");
            Assert.AreEqual(NotesRoute, navigator.ActualRoute.ToPath(), "Expected the same page.");
        }
        finally
        {
            entity.Changed -= OnChanged;
        }
    }

    /// <summary>
    /// The services of a region, with a notifier and a status that count who listens to them.
    /// </summary>
    private sealed class CountingServices(IServiceProvider services) : IServiceProvider
    {
        public CountingNotifier Notifier { get; } = new();

        public CountingStatus Status { get; } = new();

        public object? GetService(Type serviceType)
         => serviceType == typeof(IRouteNotifier) ? Notifier
            : serviceType == typeof(INavigationStatus) ? Status
            : services.GetService(serviceType);
    }

    private sealed class CountingNotifier : IRouteNotifier
    {
        public int Listeners { get; private set; }

        public event EventHandler<RouteChangedEventArgs> RouteChanged
        {
            add => Listeners++;
            remove => Listeners--;
        }
    }

    private sealed class CountingStatus : INavigationStatus
    {
        public int Listeners { get; private set; }

        public event EventHandler<global::Ecierge.Uno.Navigation.Routing.Route> NavigationStarted { add { } remove { } }

        public event EventHandler<NavigationResponse> NavigationFinished { add { } remove { } }

        public event EventHandler<NavigationFailedResponse> NavigationFailed { add { } remove { } }

        public event EventHandler<NavigationEntityLoadingEventArgs> EntityLoading
        {
            add => Listeners++;
            remove => Listeners--;
        }
    }

    /// <summary>
    /// A root navigator that the bar follows; the test does not navigate it.
    /// </summary>
    private sealed class CountedNavigator(IServiceProvider services) : Navigator(services)
    {
        protected override ValueTask<NavigationResult> NavigateCoreAsync(NavigationRequest request) => throw new NotSupportedException();
    }

    /// <summary>
    /// Gives the item of a breadcrumb once its button is loaded, which is when the item starts to listen to it. It is
    /// looked up again after every wait, because WinUI may create the items again in a later layout.
    /// </summary>
    private static async Task<BreadcrumbBarItem> LoadedItemOfAsync(NavigationBreadcrumbBar bar, string title)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            bar.UpdateLayout();
            var item = UIHelper.GetChildren<BreadcrumbBarItem>(bar).SingleOrDefault(item => (item.Content as NavigationBreadcrumb)?.Title == title);
            if (item is not null && ButtonOf(item) is { IsLoaded: true }) return item;

            await Task.Delay(20);
        }

        throw new TimeoutException($"The breadcrumb '{title}' has no loaded button.");
    }

    private static Button? ButtonOf(BreadcrumbBarItem item) => UIHelper.GetChild<Button>("PART_ItemButton", item);

    private static EntityNavigationDataMap EntityMap => TestRootRegion.Services.GetRequiredService<EntityNavigationDataMap>();

    /// <summary>
    /// Shows a bar above the region of a root navigator of its own.
    /// </summary>
    /// <param name="follow">Gives the navigator that the bar follows instead of the root navigator.</param>
    private static async Task<(Navigator Navigator, NavigationBreadcrumbBar Bar, StackPanel Panel)> CreateBarAsync(Func<Navigator, Navigator>? follow = null)
    {
        var host = new ContentControl();
        var panel = new StackPanel();
        panel.Children.Add(host);
        await UIHelper.Load(panel);
        var navigator = TestRootRegion.Attach(host).Navigator;
        // The bar finds the navigator of this test, not the one of the window of the app
        panel.SetValue(NavigationProperties.RootNavigatorProperty, follow?.Invoke(navigator) ?? navigator);
        var bar = new NavigationBreadcrumbBar();
        panel.Children.Insert(0, bar);
        await UIHelper.WaitForLoaded(bar);
        return (navigator, bar, panel);
    }

    /// <summary>
    /// Takes the bar out of the tree and puts it back twice at once: WinUI raises the second Unloaded after the bar is
    /// in the tree again.
    /// </summary>
    private static async Task PutBackTwiceAsync(StackPanel panel, NavigationBreadcrumbBar bar)
    {
        for (var move = 0; move < 2; move++)
        {
            panel.Children.Remove(bar);
            panel.Children.Insert(0, bar);
        }

        await UIHelper.WaitForLoaded(bar);
        await UIHelper.WaitForIdle();
    }

    /// <summary>
    /// Opens the page of the notes with an entity that is not loaded, and returns once the navigation waits for its load.
    /// </summary>
    /// <returns>The navigation, which ends when the entity has loaded.</returns>
    private static async Task<Task> NavigateUntilEntityLoadingAsync(Navigator navigator, object initiator, NavigationEntity<Entity> handle)
    {
        var waiting = new TaskCompletionSource();
        void OnEntityLoading(object? sender, NavigationEntityLoadingEventArgs args) => waiting.TrySetResult();
        navigator.NavigationStatus.EntityLoading += OnEntityLoading;
        try
        {
            var navigation = navigator.NavigateRouteAsync(initiator, NotesRoute, NavigationData.Empty.Add("name", handle)).AsTask();
            await Task.WhenAny(waiting.Task, navigation);
            await UIHelper.WaitForIdle();
            return navigation;
        }
        finally
        {
            navigator.NavigationStatus.EntityLoading -= OnEntityLoading;
        }
    }

    /// <summary>
    /// Shows a bar while a navigation waits for the entity, then takes the bar out of the tree. The caller gets no
    /// reference that keeps the bar.
    /// </summary>
    /// <param name="handle">The entity of the page, whose load the test ends.</param>
    private static async Task<(WeakReference<NavigationBreadcrumbBar> Bar, Task Navigation)> ShowAndRemoveBarAsync(NavigationEntity<Entity> handle)
    {
        var (navigator, bar, panel) = await CreateBarAsync();
        var navigation = await NavigateUntilEntityLoadingAsync(navigator, panel, handle);
        Assert.AreEqual("Second page", TitlesOf(bar), "Expected the bar to wait for the load of the entity.");

        panel.Children.Remove(bar);
        await UIHelper.WaitForIdle();

        return (new WeakReference<NavigationBreadcrumbBar>(bar), navigation);
    }

    /// <summary>
    /// Collects the garbage until the object is gone, a few times at most: what a control holds is let go over the
    /// next turns of the thread of the user interface.
    /// </summary>
    /// <param name="reference">The object to look for.</param>
    private static async Task<bool> IsCollectedAsync<T>(WeakReference<T> reference)
        where T : class
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            await UIHelper.WaitForIdle();
            await Task.Run(() =>
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            });
            if (!IsAlive(reference)) return true;
        }

        return false;
    }

    // A method of its own: a build for debugging keeps the target that a longer method has read
    private static bool IsAlive<T>(WeakReference<T> reference)
        where T : class
     => reference.TryGetTarget(out _);

    private static string TitlesOf(NavigationBreadcrumbBar bar)
     => string.Join("/", BreadcrumbsOf(bar)?.Select(item => item.Title) ?? []);

    private static IEnumerable<NavigationBreadcrumb>? BreadcrumbsOf(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is BreadcrumbBar { ItemsSource: IEnumerable<NavigationBreadcrumb> items }) return items;
            if (BreadcrumbsOf(child) is { } found) return found;
        }

        return null;
    }
}
