namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Tests.Doubles;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

/// <summary>
/// The controls start navigations from the handlers of their events, such as the back button and the selection of an
/// item. Nobody can catch what leaves such a handler, and the application would end.
/// </summary>
[TestClass, UnitTestCategory, NavigationTestCategory]
public class ControlEventTests
{
    private static NavigationTestHost CreateHost(FakeLoggerProvider logs)
     => TestRoutes.CreateHost(new BuildingServer(), services => services.AddSingleton<ILoggerProvider>(logs));

    [TestMethod]
    [DataRow(true, DisplayName = "a listener of the start")]
    [DataRow(false, DisplayName = "a listener of the end")]
    public async Task A_listener_that_fails_in_a_navigation_of_an_event_must_be_logged_and_not_fail_the_handler(bool isStart)
    {
        var logs = new FakeLoggerProvider();
        using var host = CreateHost(logs);
        await host.Root.NavigateRouteAsync(this, "Login");
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var failure = new InvalidOperationException("The listener failed.");
        if (isStart) host.Status.NavigationStarted += (_, _) => throw failure;
        else host.Status.NavigationFinished += (_, _) => throw failure;

        // As the handler of a back button does
        await host.Root.HandleEventAsync("BackRequested", async () => await host.Root.GoBackAsync(this));

        var entry = Assert.ContainsSingle(logs.Collector.GetSnapshot().Where(e => e.Level == LogLevel.Error), "Expected one error in the log.");
        Assert.AreSame(failure, entry.Exception, "Expected the log to carry the exception.");
        Assert.Contains("BackRequested", entry.Message, "Expected the log to name the event.");
    }

    [TestMethod]
    public async Task An_event_that_fails_after_the_services_of_its_region_were_disposed_must_be_logged()
    {
        var logs = new FakeLoggerProvider();
        using var host = CreateHost(logs);
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var left = host.Root.ChildNavigator!;
        var failure = new InvalidOperationException("The navigation failed.");

        await left.HandleEventAsync("SelectionChanged", () =>
        {
            // As the services of the region of a page that the navigation leaves
            ((IDisposable)left.ServiceProvider).Dispose();
            throw failure;
        });

        var entry = Assert.ContainsSingle(logs.Collector.GetSnapshot().Where(e => e.Level == LogLevel.Error), "Expected one error in the log.");
        Assert.AreSame(failure, entry.Exception, "Expected the failure of the navigation, not one of the log.");
    }

    [TestMethod]
    public async Task An_event_of_a_region_whose_services_are_disposed_already_must_not_fail_the_handler()
    {
        var logs = new FakeLoggerProvider();
        using var host = CreateHost(logs);
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");
        var left = host.Root.ChildNavigator!;
        ((IDisposable)left.ServiceProvider).Dispose();

        // The control of a page that was left can still raise an event
        var handling = left.HandleEventAsync("SelectionChanged", async () => await left.NavigateRouteAsync(this, "Assets"));
        await ((Task)handling).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        Assert.IsNull(handling.Exception, "Expected nothing to leave the handler.");
    }
}
