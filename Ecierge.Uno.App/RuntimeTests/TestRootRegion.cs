namespace Ecierge.Uno.App.RuntimeTests;

using System;

using Ecierge.Uno.App.Presentation;
using Ecierge.Uno.Navigation;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

using NavigationProperties = global::Ecierge.Uno.Navigation.Navigation;
using Region = global::Ecierge.Uno.Navigation.Regions.NavigationRegion;

/// <summary>
/// Gives a test a navigation of its own with the routes of the sample app, next to the one of the window.
/// </summary>
internal static class TestRootRegion
{
    /// <summary>
    /// Gets the services of the sample app.
    /// </summary>
    /// <exception cref="InvalidOperationException">The host of the app is not built.</exception>
    public static IServiceProvider Services
     => ((App)Application.Current).Host?.Services ?? throw new InvalidOperationException("The host of the app is not built.");

    /// <summary>
    /// Attaches a root region to a control, the way <see cref="WindowExtensions"/> attaches the one of a window.
    /// </summary>
    /// <param name="root">The control that shows the pages.</param>
    /// <returns>The root region.</returns>
    /// <exception cref="InvalidOperationException">The app has no window, or the region was not attached.</exception>
    public static Region Attach(ContentControl root)
    {
        var rootSegment = new NameSegment(
            Qualifiers.Root,
            Services.GetRequiredService<IViewRegistry>()[typeof(Shell)],
            isDefault: true,
            nested: Services.GetRequiredService<IRouteRegistry>().RootSegment.Nested
        );
        return Attach(root, Services, rootSegment);
    }

    /// <summary>
    /// Attaches a root region with routes of the test to a control.
    /// </summary>
    /// <param name="root">The control that shows the pages.</param>
    /// <param name="services">The services with the routes.</param>
    /// <param name="rootSegment">The root segment of the routes.</param>
    /// <returns>The root region.</returns>
    /// <exception cref="InvalidOperationException">The app has no window, or the region was not attached.</exception>
    public static Region Attach(ContentControl root, IServiceProvider services, NameSegment rootSegment)
    {
        var window = ((App)Application.Current).MainWindow ?? throw new InvalidOperationException("The app has no window.");
        root.AttachRootNavigationRegion(new NavigationScope(services.CreateScope(), window, rootSegment, root));
        return root.GetValue(NavigationProperties.InfoProperty) as Region
            ?? throw new InvalidOperationException("The root region is not attached.");
    }
}