namespace Ecierge.Uno.App.RuntimeTests;

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Navigators;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using global::Uno.UI.RuntimeTests;

using NavigationProperties = global::Ecierge.Uno.Navigation.Navigation;
using Region = global::Ecierge.Uno.Navigation.Regions.NavigationRegion;
using RegionProperties = global::Ecierge.Uno.Navigation.NavigationRegion;

/// <summary>
/// A navigation view that shows the pages in its content and selects the item of the page when the navigation has ended.
/// </summary>
[TestClass]
[RunsOnUIThread]
public sealed class NavigationViewContentNavigatorTests
{
    [TestMethod]
    public async Task The_item_of_the_page_must_be_selected_when_the_navigation_has_ended()
    {
        var (navigator, _, selected, services) = await CreateRootAsync();
        using var __ = services;

        await navigator.NavigateRouteAsync(this, "First");
        await navigator.NavigateRouteAsync(this, "Second");

        Assert.AreEqual("First, Second", string.Join(", ", selected.Names), "Expected one selection for each page.");
    }

    [TestMethod]
    public async Task The_item_of_a_page_that_another_one_replaced_must_not_be_selected()
    {
        var (navigator, view, selected, services) = await CreateRootAsync();
        using var _ = services;
        var replaced = navigator.NavigateRouteAsync(this, "First").AsTask();

        await navigator.NavigateRouteAsync(this, "Second");
        await replaced.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.IsInstanceOfType<SecondView>(view.Content, "Expected the newer page to be shown.");
        Assert.AreEqual("Second", string.Join(", ", selected.Names), "Expected only the item of the page that is shown.");
    }

    [TestMethod]
    public async Task The_item_of_a_page_whose_region_was_emptied_must_not_be_selected()
    {
        var (navigator, view, selected, services) = await CreateRootAsync();
        using var _ = services;
        var replaced = navigator.NavigateRouteAsync(this, "First").AsTask();

        Assert.IsTrue(navigator.TryClear(), "Expected the content to be removed.");
        await replaced.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.IsNull(view.Content, "Expected the region to stay empty.");
        Assert.AreEqual(string.Empty, string.Join(", ", selected.Names), "Expected no item without its page.");
    }

    public sealed class FirstView : Grid { }

    public sealed class SecondView : Grid { }

    /// <summary>
    /// The names of the segments whose items were selected, in order.
    /// </summary>
    private sealed class Selected
    {
        public List<string> Names { get; } = new();
    }

    private sealed class RecordingItemSelector(Selected selected) : ItemSelector<NavigationView>
    {
        public override NavigationResult SelectItem(NavigationView target, Navigator navigator, NavigationRequest request)
        {
            selected.Names.Add(request.NameSegment.Name);
            return new NavigationResult(request);
        }
    }

    private sealed record TestRoot(Navigator Navigator, NavigationView View, Selected Selected, ServiceProvider Services);

    private static async Task<TestRoot> CreateRootAsync()
    {
        var view = new NavigationView();
        RegionProperties.SetNavigatorType(view, typeof(NavigationViewContentNavigator));
        RegionProperties.SetItemSelectorType(view, typeof(RecordingItemSelector));
        await UIHelper.Load(view);

        var window = ((App)Application.Current).MainWindow ?? throw new InvalidOperationException("The app has no window.");
        var selected = new Selected();
        var collection = new ServiceCollection();
        collection.AddLogging();
        collection.AddSingleton<IAuthorizationService, DemoAuthorizationService>();
        collection.AddNavigation(routeBuilder: (views, _, routes) =>
        {
            views.Register(new ViewMap<FirstView>(), new ViewMap<SecondView>());
            routes.Register((v, _) => [
                new NameSegment("First", v[typeof(FirstView)]),
                new NameSegment("Second", v[typeof(SecondView)])
            ]);
        });
        collection.AddSingleton(selected);
        collection.AddTransient<RecordingItemSelector>();
        var services = collection.BuildServiceProvider();
        view.AttachRootNavigationRegion(
            new NavigationScope(services.CreateScope(), window, services.GetRequiredService<IRouteRegistry>().RootSegment, view));
        return new TestRoot(((Region)view.GetValue(NavigationProperties.InfoProperty)!).Navigator, view, selected, services);
    }
}
