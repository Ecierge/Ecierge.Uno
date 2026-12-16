namespace Ecierge.Uno.Navigation;

using System;
using System.Threading.Tasks;

using Ecierge.Uno.Navigation.Routing;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

/// <summary>
/// Opens the pages that links name.
/// </summary>
public static class DeepLinkExtensions
{
    /// <summary>
    /// Opens the page that a link names. The shell and the pages that the link has in common with what is shown stay as
    /// they are, and the rules decide whether the user may see the page, like for any other navigation.
    /// </summary>
    /// <param name="navigator">Any navigator of the window.</param>
    /// <param name="initiator">The object that starts the navigation.</param>
    /// <param name="link">The link.</param>
    /// <param name="historyMode">What the navigation does to the history.</param>
    /// <returns>
    /// The response of the navigation. It is a failure when the link does not name a page of the application, with the
    /// reason; a link of the application that names no page is a failure too, with the exception.
    /// </returns>
    public static async ValueTask<NavigationResponse> NavigateToLinkAsync(
        this Navigator navigator,
        object initiator,
        Uri link,
        HistoryMode historyMode = HistoryMode.Push
    )
    {
        navigator = navigator ?? throw new ArgumentNullException(nameof(navigator));
        link = link ?? throw new ArgumentNullException(nameof(link));

        var root = navigator.RootNavigator;
        var options = root.ServiceProvider.GetRequiredService<IOptions<NavigationOptions>>().Value;
        if (DeepLinkMapper.ToRoutePath(link, options) is not { } path)
            return new NavigationFailedResponse(root.ActualRoute, root) { Errors = [$"'{link.WithoutSecrets()}' is not a link to a page of the application"] };

        if (!root.TryResolveRoute(path, null, out var resolved, out var error))
            return new NavigationFailedResponse(root.ActualRoute, root) { Error = error, Errors = [error.Message] };

        var route = WithShownHandles(resolved.Route, root.ActualRoute, root.ServiceProvider);
        return await root.NavigateToAsync(initiator, route, historyMode);
    }

    /// <summary>
    /// The pages that the link has in common with what is shown stay as they are, so the pages below them get the
    /// handles that those pages hold: a handle of its own would load the entity again, and could fail without a
    /// network.
    /// </summary>
    private static Routing.Route WithShownHandles(Routing.Route route, Routing.Route shown, IServiceProvider serviceProvider)
    {
        var shared = route.CommonPrefixLength(shown);
        var data = route.Data;
        for (var index = 0; index < route.Segments.Length; index++)
        {
            if (route.Segments[index] is not DataSegmentInstance { DataSegment: var segment } step) continue;

            if (index < shared)
            {
                if (shown.Data.TryGetValue(segment.Name, out var held)) data = data.SetItem(segment.Name, held);
            }
            else if (segment.DataMap is { } mapType)
            {
                // The handle that reading the link made holds the handles above it that were replaced just now. The
                // handle of a page that stays is kept, as a dialog of the same entity shares it when it fits the place
                var map = (INavigationDataMap)serviceProvider.GetRequiredService(mapType);
                var isRead = data.TryGetValue(segment.Name, out var held)
                    && route.Data.TryGetValue(segment.Name, out var read)
                    && ReferenceEquals(held, read);
                var seen = (isRead ? data.Remove(segment.Name) : data).AsSeenBy(segment, serviceProvider);
                data = data.SetItem(segment.Name, map.GetOrCreateEntity(seen, segment.Name, step.Primitive));
            }
        }

        return route with { Data = data };
    }
}
