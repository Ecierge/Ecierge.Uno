namespace Ecierge.Uno.App.RuntimeTests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Ecierge.Uno.App.Presentation;
using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Controls;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using global::Uno.UI.RuntimeTests;

using NavigationProperties = global::Ecierge.Uno.Navigation.Navigation;
using Region = global::Ecierge.Uno.Navigation.Regions.NavigationRegion;

/// <summary>
/// The breadcrumb bar in a live tree with the routes of the sample app.
/// </summary>
[TestClass]
[RunsOnUIThread]
public sealed class NavigationBreadcrumbBarTests
{
    [TestMethod]
    public async Task The_bar_must_show_the_title_of_a_page_while_the_navigation_waits_for_its_entity()
    {
        var host = new ContentControl();
        var panel = new StackPanel();
        panel.Children.Add(host);
        await UIHelper.Load(panel);
        var navigator = CreateRootNavigator(host);
        // The bar finds the navigator of this test, not the one of the window of the app
        panel.SetValue(NavigationProperties.RootNavigatorProperty, navigator);
        var bar = new NavigationBreadcrumbBar();
        panel.Children.Insert(0, bar);
        await UIHelper.WaitForLoaded(bar);
        var waiting = new TaskCompletionSource();
        void OnEntityLoading(object? sender, NavigationEntityLoadingEventArgs args) => waiting.TrySetResult();
        navigator.NavigationStatus.EntityLoading += OnEntityLoading;
        try
        {
            var navigation = navigator.NavigateRouteAsync(this, "Second/sunset-tower/Notes").AsTask();

            await waiting.Task;
            await UIHelper.WaitForIdle();

            Assert.AreEqual("Second page", string.Join("/", TitlesOf(bar)), "Expected the title of the page while its entity loads.");
            await navigation;
        }
        finally
        {
            navigator.NavigationStatus.EntityLoading -= OnEntityLoading;
        }
    }

    // The root navigator the way WindowExtensions.NavigateAsync attaches it, with the routes of the sample app
    private static Navigator CreateRootNavigator(ContentControl root)
    {
        var app = (App)Application.Current;
        var services = app.Host?.Services ?? throw new InvalidOperationException("The host of the app is not built.");
        var rootSegment = new NameSegment(
            Qualifiers.Root,
            services.GetRequiredService<IViewRegistry>()[typeof(Shell)],
            isDefault: true,
            nested: services.GetRequiredService<IRouteRegistry>().RootSegment.Nested);
        var scope = new NavigationScope(services.CreateScope(), app.MainWindow ?? throw new InvalidOperationException("The app has no window."), rootSegment, root);
        root.AttachRootNavigationRegion(scope);
        var region = root.GetValue(NavigationProperties.InfoProperty) as Region;
        return region?.Navigator ?? throw new InvalidOperationException("The root region is not attached.");
    }

    private static IEnumerable<string> TitlesOf(DependencyObject parent)
    {
        for (var index = 0; index < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(parent, index);
            if (child is BreadcrumbBar { ItemsSource: IEnumerable<NavigationBreadcrumb> items })
                return items.Select(item => item.Title).ToList();
            if (TitlesOf(child).ToList() is { Count: > 0 } found) return found;
        }

        return [];
    }
}
