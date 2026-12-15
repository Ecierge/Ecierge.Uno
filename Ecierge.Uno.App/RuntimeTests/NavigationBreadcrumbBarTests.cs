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
        var waiting = new TaskCompletionSource();
        void OnEntityLoading(object? sender, NavigationEntityLoadingEventArgs args) => waiting.TrySetResult();
        navigator.NavigationStatus.EntityLoading += OnEntityLoading;
        try
        {
            var navigation = navigator.NavigateRouteAsync(this, NotesRoute, NavigationData.Empty.Add("name", handle)).AsTask();
            await Task.WhenAny(waiting.Task, navigation);
            await UIHelper.WaitForIdle();

            Assert.AreEqual("Second page", TitlesOf(bar), "Expected the title of the page while its entity loads.");

            release.SetResult(new Entity("sunset-tower", "Sunset Tower"));
            await navigation;
            await UIHelper.WaitForIdle();

            Assert.AreEqual("Sunset Tower/Notes", TitlesOf(bar), "Expected the name of the entity once it has loaded.");
        }
        finally
        {
            navigator.NavigationStatus.EntityLoading -= OnEntityLoading;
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
