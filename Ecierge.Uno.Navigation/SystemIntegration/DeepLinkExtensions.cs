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
    /// reason. A link of the application that names no page is a failure too, with the exception, and so is a page or a
    /// dialog that cannot be shown, also when its view or its data map throws: whoever opens a link did not write it, so
    /// nothing of what the link names is thrown.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="navigator"/> or <paramref name="link"/> is <see langword="null"/>.
    /// </exception>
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

        NavigationFailedResponse Failed(Exception error) => new(root.ActualRoute, root) { Error = error, Errors = [error.Message] };
#pragma warning disable CA1031 // Do not catch general exception types
        try
        {
            // Reading the route creates the data maps of its values, which can fail too
            if (!root.TryResolveRoute(path, null, out var resolved, out var error)) return Failed(error);

            var route = WithShownHandles(resolved.Route, root);
            return await root.NavigateToAsync(initiator, route, historyMode);
        }
        catch (Exception ex)
        {
            return Failed(ex);
        }
#pragma warning restore CA1031 // Do not catch general exception types
    }

    /// <summary>
    /// The pages that the link has in common with what is shown stay as they are, so the pages below them get the
    /// handles that those pages hold: a handle of its own would load the entity again, and could fail without a
    /// network. A handle is taken from the navigator of its page, because a dialog that is open can use the name of the
    /// data of a page for another value.
    /// </summary>
    internal static Routing.Route WithShownHandles(Routing.Route route, Navigator root)
    {
        var shared = route.CommonPrefixLength(root.ActualRoute);
        var serviceProvider = root.ServiceProvider;
        var owner = root;
        var data = route.Data;
        for (var index = 0; index < route.Segments.Length; index++)
        {
            if (route.Segments[index] is not DataSegmentInstance { DataSegment: var segment } step) continue;

            if (index < shared)
            {
                // The first navigator whose route reaches the step shows the page of the step
                while (owner.Route.Segments.Length <= index && owner.ChildNavigator is { } child) owner = child;
                if (owner.Route.Data.TryGetValue(segment.Name, out var held)) data = data.SetItem(segment.Name, held);
            }
            else if (segment.DataMap is { } mapType)
            {
                // The handle that reading the link made holds the handles above it that were replaced just now. The
                // handle of a page that stays is kept, as a dialog of the same entity shares it when it fits the place
                var map = (INavigationDataMap)serviceProvider.GetRequiredService(mapType);
                var isRead = data.TryGetValue(segment.Name, out var held)
                    && route.Data.TryGetValue(segment.Name, out var read)
                    && ReferenceEquals(held, read);
                var seen = (isRead ? data.Remove(segment.Name) : data).AsSeenBy(segment, serviceProvider, route.Segments);
                data = data.SetItem(segment.Name, map.GetOrCreateEntity(seen, segment.Name, step.Primitive));
            }
            else
            {
                // A page that stays may have put its value under the name just now, and the link names another one
                data = data.SetItem(segment.Name, step.Primitive);
            }
        }

        return route with { Data = data };
    }
}
