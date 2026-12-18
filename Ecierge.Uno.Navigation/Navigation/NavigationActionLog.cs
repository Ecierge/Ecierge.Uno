namespace Ecierge.Uno.Navigation;

using System;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// Reports the failures of the navigations that the actions of a page start. Nobody awaits what an action returns and
/// the user interface swallows what it throws, so a button whose navigation fails would do nothing and say nothing.
/// </summary>
internal static class NavigationActionLog
{
    /// <summary>
    /// Starts the navigation of an action and logs it when it fails, whether the start throws or the navigation that
    /// it returns throws or answers with a failure. The failure still reaches the caller.
    /// </summary>
    /// <param name="action">The name of the action.</param>
    /// <param name="navigator">
    /// The navigator that the action navigates through. It gives the logger before the navigation starts, because the
    /// navigation may leave the page of the action and dispose the services of its region.
    /// </param>
    /// <param name="target">What the action navigates to: the text of a route or the name of a segment.</param>
    /// <param name="navigate">Starts the navigation.</param>
    /// <returns>The navigation that <paramref name="navigate"/> started.</returns>
    internal static ValueTask<NavigationResponse> Run(string action, Navigator navigator, string? target, Func<ValueTask<NavigationResponse>> navigate)
    {
        var logger = CreateLogger(navigator);
        try
        {
            return Observe(action, logger, target, navigate());
        }
        catch (Exception ex)
        {
            Log(logger, action, target, ex);
            throw;
        }
    }

    private static async ValueTask<NavigationResponse> Observe(string action, ILogger? logger, string? target, ValueTask<NavigationResponse> navigation)
    {
        NavigationResponse response;
        try
        {
            response = await navigation;
        }
        catch (Exception ex)
        {
            Log(logger, action, target, ex);
            throw;
        }

        // A failure that is returned instead of thrown is not seen either, such as an entity that did not load
        if (response is NavigationFailedResponse failed) Log(logger, action, target, failed);
        return response;
    }

    private static void Log(ILogger? logger, string action, string? target, Exception exception)
     => logger?.LogError(exception, "The action {Action} could not navigate to '{Target}'", action, target);

    private static void Log(ILogger? logger, string action, string? target, NavigationFailedResponse failed)
     => logger?.Log(
            // A refusal of the rules is an expected answer, not a fault
            failed is NavigationDeniedResponse ? LogLevel.Warning : LogLevel.Error,
            failed.Error,
            "The action {Action} could not navigate to '{Target}': {Errors}",
            action,
            target,
            string.Join("; ", failed.Errors)
        );

    private static ILogger? CreateLogger(Navigator navigator)
     => navigator.ServiceProvider.GetService<ILoggerFactory>()?.CreateLogger(typeof(NavigationActionLog).FullName!);
}
