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
        // Two moves at once: WinUI raises the second Unloaded after the bar is in the tree again
        for (var move = 0; move < 2; move++)
        {
            panel.Children.Remove(bar);
            panel.Children.Insert(0, bar);
        }

        await UIHelper.WaitForLoaded(bar);
        await UIHelper.WaitForIdle();
        var entity = EntityMap.CreateEntity(new Entity("sunset-tower", "Sunset Tower"));

        await navigator.NavigateRouteAsync(this, NotesRoute, NavigationData.Empty.Add("name", entity));
        await UIHelper.WaitForIdle();

        Assert.AreEqual("Sunset Tower/Notes", TitlesOf(bar), "Expected the breadcrumbs of the page that was opened after the moves.");
    }

    private static EntityNavigationDataMap EntityMap => TestRootRegion.Services.GetRequiredService<EntityNavigationDataMap>();

    /// <summary>
    /// Shows a bar above the region of a root navigator of its own.
    /// </summary>
    private static async Task<(Navigator Navigator, NavigationBreadcrumbBar Bar, StackPanel Panel)> CreateBarAsync()
    {
        var host = new ContentControl();
        var panel = new StackPanel();
        panel.Children.Add(host);
        await UIHelper.Load(panel);
        var navigator = TestRootRegion.Attach(host).Navigator;
        // The bar finds the navigator of this test, not the one of the window of the app
        panel.SetValue(NavigationProperties.RootNavigatorProperty, navigator);
        var bar = new NavigationBreadcrumbBar();
        panel.Children.Insert(0, bar);
        await UIHelper.WaitForLoaded(bar);
        return (navigator, bar, panel);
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
