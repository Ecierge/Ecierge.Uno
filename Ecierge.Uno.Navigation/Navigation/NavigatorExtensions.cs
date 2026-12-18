namespace Ecierge.Uno.Navigation;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Ecierge.Uno.Navigation.Navigators;
using Ecierge.Uno.Navigation.Routing;

using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// A route that was read from text, with the navigator whose region it starts in.
/// </summary>
/// <param name="Navigator">The navigator whose region the route starts in.</param>
/// <param name="Route">The route, relative to the region of the navigator.</param>
/// <param name="Path">The text of the route, split into where it starts and the names that follow.</param>
internal sealed record ResolvedRoute(Navigator Navigator, Routing.Route Route, RoutePath Path);

/// <summary>
/// Navigation of routes, segments and dialogs through a navigator, and going back and forward in the history.
/// </summary>
public static class NavigatorExtensions
{
    private static Navigator? GetAncestor(this Navigator navigator, int levels)
    {
        var ancestor = navigator;
        for (var i = 0; i < levels && ancestor is not null; i++)
        {
            ancestor = ancestor.Parent;
        }

        return ancestor;
    }

    /// <summary>
    /// Reads the text of a route, and finds the navigator whose region the route starts in.
    /// </summary>
    internal static bool TryResolveRoute(
        [NotNull] this Navigator navigator,
        string text,
        INavigationData? navigationData,
        [NotNullWhen(true)] out ResolvedRoute? resolved,
        [NotNullWhen(false)] out Exception? error
    )
    {
        resolved = null;
        if (!RoutePath.TryParse(text, out var path))
        {
            error = new FormatException($"'{text}' is not a well formed route.");
            return false;
        }

        Navigator? start = path.Start switch
        {
            RoutePathStart.Root => navigator.RootNavigator,
            RoutePathStart.Nested => navigator.ChildNavigator,
            RoutePathStart.Parent => navigator.GetAncestor(path.Levels),
            RoutePathStart.Back => null,
            _ => navigator
        };
        if (start is null)
        {
            error = path.Start == RoutePathStart.Back
                ? new InvalidOperationException("A route that goes back has no segments.")
                : new InvalidOperationException($"There is no region for the route '{text}': the region '{navigator.Region.Segment.Name}' has no {(path.Start == RoutePathStart.Nested ? "child" : "parent")} region to start in.");
            return false;
        }

        if (!TryParseSegments(start, path.Segments, navigationData, out var route, out error)) return false;

        resolved = new ResolvedRoute(start, route, path);
        return true;
    }

    /// <summary>
    /// Finds the dialog among the nested segments of the segment and of the segments above it.
    /// </summary>
    private static DialogSegment? FindDialogAbove(RouteSegment? segment, string dialogName)
    {
        for (var current = segment; current is not null; current = current.ParentSegment)
        {
            if (current.Nested.OfType<DialogSegment>().FirstOrDefault(dialog => dialog.Name == dialogName) is { } found)
                return found;
        }

        return null;
    }

    /// <summary>
    /// Completes a text that names a dialog where the value of a segment is expected: the value comes from the data of
    /// the route, as that of the last segment of a text does. An optional value that the data does not have is left
    /// out.
    /// </summary>
    private static bool TryAppendSkippedValue(
        NameSegment owner,
        DataSegment dataSegment,
        IServiceProvider serviceProvider,
        List<RouteSegmentInstance> instances,
        ref INavigationData data,
        Routing.Route? above,
        [NotNullWhen(false)] out Exception? error
    )
    {
        error = null;
        if (!data.ContainsKey(dataSegment.Name))
        {
            if (dataSegment.IsMandatory) error = new MissingRouteDataException(owner);
            return error is null;
        }

        try
        {
            data = NameSegment.AppendValue(dataSegment, serviceProvider, instances, data, above);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            error = ex;
            return false;
        }
    }

    private static bool TryParseSegments(
        Navigator navigator,
        IReadOnlyList<string> tokens,
        INavigationData? navigationData,
        [NotNullWhen(true)] out Routing.Route? route,
        [NotNullWhen(false)] out Exception? error
    )
    {
        route = null;
        error = null;
        var above = navigator.Parent?.Route;
        var data = (above?.Data ?? NavigationData.Empty).Union(navigationData);
        var instances = new List<RouteSegmentInstance>(tokens.Count + 2);

        // The last navigable segment from which nested segments are searched
        RouteSegment current = navigator.Region.Segment is { DataSegment: { } regionData }
            ? regionData
            : navigator.Region.Segment;

        foreach (var token in tokens)
        {
            // A value writes a leading dialog qualifier as an escape, so the token is a dialog also where a value is
            // expected
            var isDialog = token.StartsWith(Qualifiers.Dialog, StringComparison.Ordinal);
            if (isDialog && current is NameSegment { DataSegment: { } skipped } owner)
            {
                if (!TryAppendSkippedValue(owner, skipped, navigator.ServiceProvider, instances, ref data, above, out error)) return false;
                // The dialogs of the pages below the value are offered by the page itself when the value is optional
                current = skipped;
            }

            RouteSegment? next;
            if (current is NameSegment { DataSegment: { } valueSegment })
            {
                // The next is data: the token is its value
                next = valueSegment;
            }
            else if (isDialog)
            {
                // The next is dialog: one of the segments that the text passed offers it, else a region around the
                // navigator does. The pages of the text do not exist yet when a link is read, so the regions cannot
                // be asked.
                var dialogName = token[Qualifiers.Dialog.Length..];
                next = FindDialogAbove(current, dialogName);
                if (next is null)
                {
                    try
                    {
                        next = navigator.FindDialogSegmentToNavigate(dialogName);
                    }
                    catch (NestedSegmentMissingException ex)
                    {
                        error = ex;
                        return false;
                    }
                }
            }
            else
            {
                // The next is nested
                next = current.Nested.FirstOrDefault(s => s.Name == token);
            }

            if (next is null)
            {
                error = new NestedSegmentNotFoundException(current, token);
                return false;
            }

            switch (next)
            {
                case DialogSegment dialog:
                    instances.Add(new DialogSegmentInstance(dialog));
                    break;
                case NameSegment name:
                    instances.Add(new NameSegmentInstance(name));
                    break;
                case DataSegment value:
                    var primitive = RoutePath.UnescapeValue(token);
                    if (value.DataMap is { } mapType)
                    {
                        // The handle that the routes above already hold is shared when the value is the same
                        var map = (INavigationDataMap)navigator.ServiceProvider.GetRequiredService(mapType);
                        var steps = above is null ? instances : above.Segments.Concat(instances);
                        data = data.SetItem(value.Name, map.GetOrCreateEntity(data.AsSeenBy(value, navigator.ServiceProvider, steps), value.Name, primitive));
                    }
                    else
                    {
                        // The value of the text counts over what the caller gave under the name of the segment
                        data = data.SetItem(value.Name, primitive);
                    }

                    instances.Add(new DataSegmentInstance(value, primitive, null));
                    break;
                default:
                    error = new NotSupportedException("Not supported route segment");
                    return false;
            }

            current = next;
        }

        try
        {
            var (withDefaults, missing) = NameSegment.AppendDefaultSegments(
                current, parent => parent.Nested.FirstOrDefault(s => s.IsDefault), navigator.ServiceProvider, instances, data, above
            );
            if (missing is not null)
            {
                // A page that needs data cannot be shown without it
                error = new MissingRouteDataException(missing);
                return false;
            }

            route = new Routing.Route(instances.ToImmutableArray(), withDefaults).WithGiven(navigationData);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            error = ex;
            return false;
        }
    }

    /// <summary>
    /// Reads a route that is written as text.
    /// </summary>
    /// <param name="navigator">The navigator whose region the route starts in, unless the text starts elsewhere.</param>
    /// <param name="route">The route text, for example <c>Menu</c>, <c>Building/id/Details</c> or <c>/Login</c>.</param>
    /// <param name="navigationData">The data to add to the route.</param>
    /// <param name="parsedRoute">The route, relative to the region that the text starts in.</param>
    /// <returns><see langword="true"/> if the text is a route.</returns>
    public static bool TryParseRoute([NotNull] this Navigator navigator, string route, INavigationData? navigationData, [NotNullWhen(true)] out Routing.Route? parsedRoute)
    {
        if (navigator.TryResolveRoute(route, navigationData, out var resolved, out _))
        {
            parsedRoute = resolved.Route;
            return true;
        }

        parsedRoute = null;
        return false;
    }

    /// <summary>
    /// Reads a route that is written as text.
    /// </summary>
    /// <param name="navigator">The navigator whose region the route starts in, unless the text starts elsewhere.</param>
    /// <param name="route">The route text.</param>
    /// <param name="navigationData">The data to add to the route.</param>
    /// <returns>The route, relative to the region that the text starts in.</returns>
    /// <exception cref="InvalidRouteException">
    /// A segment of the text is not a nested segment of the region, or a page needs data that the route does not have
    /// (<see cref="MissingRouteDataException"/>).
    /// </exception>
    /// <exception cref="NestedSegmentMissingException">No region has a dialog of a name that the text gives.</exception>
    /// <exception cref="FormatException">The text is not a well formed route.</exception>
    /// <exception cref="InvalidOperationException">
    /// The text only goes back, starts in a region that has no parent or child region to start in, or has more than one
    /// dialog; or the data holds a value that is not text for a data segment that has no data map and whose value the
    /// text does not give, whether the page of the segment is named in the text or is a default page.
    /// </exception>
    /// <exception cref="NotSupportedException">A data map does not support a value that the data holds.</exception>
    public static Routing.Route ParseRoute([NotNull] this Navigator navigator, string route, INavigationData? navigationData = null)
    {
        if (navigator.TryResolveRoute(route, navigationData, out var resolved, out var error))
            return resolved.Route;

        throw error;
    }

    /// <summary>
    /// Navigates to a route that is written as text. The text can say where the route starts (<c>/</c>, <c>./</c> or
    /// <c>../</c>), go back in the history (<c>-</c>), or show the route as the only entry of a cleared history
    /// (<c>-/</c>, which makes <paramref name="historyMode"/> <see cref="HistoryMode.Reset"/>).
    /// </summary>
    /// <param name="navigator">The navigator whose region the route starts in, unless the text starts elsewhere.</param>
    /// <param name="initiator">The object that starts the navigation.</param>
    /// <param name="route">The route text.</param>
    /// <param name="navigationData">The data to add to the route.</param>
    /// <param name="historyMode">What the navigation does to the history.</param>
    /// <returns>The response of the navigation.</returns>
    /// <exception cref="FormatException"><paramref name="route"/> is not a well formed route.</exception>
    /// <exception cref="InvalidRouteException">
    /// A segment of the text is not a nested segment of the region, or a page needs data that the route does not have
    /// (<see cref="MissingRouteDataException"/>).
    /// </exception>
    /// <exception cref="NestedSegmentMissingException">No region has a dialog of a name that the text gives.</exception>
    /// <exception cref="InvalidOperationException">
    /// The text starts in a region that has no parent or child region to start in, or has more than one dialog; the data
    /// holds a value that is not text for a data segment that has no data map and whose value the text does not give,
    /// whether the page of the segment is named in the text or is a default page; or a dialog has no view, or no
    /// navigator is registered for its view.
    /// </exception>
    /// <exception cref="NotSupportedException">A data map does not support a value that the data holds.</exception>
    public static async ValueTask<NavigationResponse> NavigateRouteAsync(
        [NotNull] this Navigator navigator,
        object initiator,
        string route,
        INavigationData? navigationData = null,
        HistoryMode historyMode = HistoryMode.Push
    )
    {
        if (!RoutePath.TryParse(route, out var path))
            throw new FormatException($"'{route}' is not a well formed route.");

        if (path.Start == RoutePathStart.Back)
            return await navigator.GoBackAsync(initiator, path.Levels);

        // Nothing leads back to the pages before this one. The history is cleared when the route is recorded, so a text
        // that cannot be read, a route that is refused or a navigation that fails does not lose it
        if (path.Start == RoutePathStart.ClearHistory)
        {
            historyMode = HistoryMode.Reset;
            // A bare -/ names no page, so the default pages of the region, which reading the text would add, are not
            // shown for it
            if (path.Segments.IsEmpty) return await navigator.ResetHistoryAsync();
        }

        var resolved = navigator.TryResolveRoute(route, navigationData, out var found, out var error)
            ? found
            : throw error;
        if (resolved.Route.Segments.Length < 1)
        {
            if (historyMode == HistoryMode.Reset) return await navigator.ResetHistoryAsync();

            // TODO: Consider another response
            return new NavigationSuccessfulResponse(resolved.Route, navigator);
        }

        return await resolved.Navigator.NavigateRouteAsync(initiator, resolved.Route, historyMode);
    }

    /// <summary>
    /// Clears the history without showing anything: the page that is shown becomes its only entry. When no page is shown,
    /// no entry is left.
    /// </summary>
    private static ValueTask<NavigationResponse> ResetHistoryAsync(this Navigator navigator)
    {
        var root = navigator.RootNavigator;
        return root.RunAsNavigationAsync(
            HistoryMode.Reset,
            NavigationMode.New,
            _ => new(new NavigationSuccessfulResponse(root.ActualRoute, navigator))
        );
    }

    /// <summary>
    /// Navigates to a route, one segment after another, each through the navigator of its own region.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The pages below a data segment are created after the entity of the segment has loaded. A load that fails ends
    /// the navigation with a <see cref="NavigationFailedResponse"/> that carries the exception and can be retried.
    /// </para>
    /// <para>
    /// When the navigation succeeds, the whole route that is shown is recorded in the history of the window, as
    /// <paramref name="historyMode"/> says. When it fails after its first pages were shown, these stay on the screen and
    /// are recorded, and a retry that succeeds takes the place of their entry. A <see cref="HistoryMode.Reset"/> that
    /// fails adds them to the history instead of clearing it.
    /// </para>
    /// <para>
    /// Only one dialog is open at a time. A route that starts with a dialog closes the one that is open, also when the
    /// navigator is inside it, and the new dialog takes its place over the page and in the history. When the open dialog
    /// refuses to close, it stays and the navigation fails.
    /// </para>
    /// <para>
    /// Going back or forward before the navigation ends gives it up: it creates no more pages, and the response is a
    /// <see cref="NavigationSupersededResponse"/>. So does a newer navigation that replaces the page that the route
    /// has reached, which before the first step is the page around the region that it starts in, or the page that its
    /// dialog is requested over, or the page that asks for the dialog while it is created, or, for a navigation that is
    /// started on the screen, takes the region that it has reached off the screen.
    /// </para>
    /// </remarks>
    /// <param name="navigator">The navigator that navigates the first segment.</param>
    /// <param name="initiator">The object that starts the navigation.</param>
    /// <param name="route">The route.</param>
    /// <param name="historyMode">What the navigation does to the history.</param>
    /// <param name="mode">How the navigation was started.</param>
    /// <returns>The response of the navigation.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="navigator"/> or <paramref name="route"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// A dialog of the route has no view, or no navigator is registered for its view.
    /// </exception>
    /// <exception cref="NotSupportedException">A segment of the route is of a kind that is not known.</exception>
    public static async ValueTask<NavigationResponse> NavigateRouteAsync(
        [NotNull] this Navigator navigator,
        object initiator,
        Routing.Route route,
        HistoryMode historyMode = HistoryMode.Push,
        NavigationMode mode = NavigationMode.New
    )
    {
        navigator = navigator ?? throw new ArgumentNullException(nameof(navigator));
        route = route ?? throw new ArgumentNullException(nameof(route));

        // Taken before anything is waited for. A dialog is opened over the page that the region shows, unless the region
        // is about to show another one, as when a new page asks for a dialog while it is created: the dialog is for that
        // page, which is not shown yet, so the navigation is given up when a newer navigation shows another page in the
        // region meanwhile. A page is shown inside the page around the region, which can get another value while the
        // first step waits, and the region stays
        var isDialogRequested = route.Segments is [{ IsDialog: true }, ..];
        // A dialog that is requested from inside another one takes its place, over the same page
        if (isDialogRequested) navigator = navigator.OutsideDialog;
        var reached = isDialogRequested && !navigator.IsNavigating
            ? new ReachedPage(navigator)
            : new ReachedPage(navigator.Parent, creating: isDialogRequested ? navigator : null);
        // A navigation that is started in a page that is hidden or covered by a dialog goes on there. One that is started
        // on the screen is left when the region that it has reached is not on the screen any more. Asked with the page,
        // not after the start is announced: a selector can hide the page meanwhile, and the page around the region stays
        var isStartedOnScreen = navigator.IsOnScreen;
        return await navigator.RunAsNavigationAsync(
            historyMode,
            mode,
            navigation => NavigateSegmentsAsync(navigation, navigator, initiator, route, historyMode, mode, reached, isStartedOnScreen),
            announced: route
        );
    }

    private static Routing.Route RequestedRouteFromRoot(Navigator navigator, Routing.Route route)
    {
        // A route that starts with a dialog names no page: the dialog goes over the pages that are shown. It can be
        // declared on a segment above the last of them, so it is not joined to them as a nested segment is
        if (route.Segments is [{ IsDialog: true }, ..])
        {
            var pages = navigator.RootNavigator.ActualRoute.WithoutDialog();
            return new(pages.Segments.AddRange(route.Segments), pages.Data.Union(route.Data)) { Given = route.Given };
        }

        if (navigator.Parent is not { } parent) return route;
        try
        {
            // The retry goes to this route, so it keeps what the caller gave
            return parent.Route.Join(route).WithGivenBelow(parent.Route, route.Given);
        }
        catch (InvalidOperationException)
        {
            return route;
        }
    }

    private static IEnumerable<INavigationEntity> EntitiesOf(IEnumerable<RouteSegmentInstance> segments, INavigationData data)
    {
        foreach (var segment in segments)
        {
            if (segment is DataSegmentInstance step
                && data.TryGetValue(step.DataSegment.Name, out var value)
                && value is INavigationEntity entity)
            {
                yield return entity;
            }
        }
    }

    // Waits until the attempt ends or a reload replaces it: an attempt that was replaced may never end. A failure of
    // the attempt is not thrown here. The wait ends too when nobody waits for the rest of the route any more, as when
    // the user closes the dialog that the route opened: the entity may never load, and the navigation is over without it
    private static async Task WaitForAttemptAsync(
        INavigationEntity entity,
        Task attempt,
        Navigator waiting,
        Func<bool> isLeft,
        CancellationToken superseded
    )
    {
        var woken = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged(object? sender, EventArgs args)
        {
            if (!ReferenceEquals(entity.LoadTask, attempt)) woken.TrySetResult();
        }

        // A dialog that closes, or a page that another navigation shows, changes the child of the region that held it
        void OnChildChanged(object? sender, NavigatorChangedEventArgs args)
        {
            if (isLeft()) woken.TrySetResult();
        }

        var regions = new List<Navigator>();
        for (var region = waiting; region is not null; region = region.Parent) regions.Add(region);

        entity.Changed += OnChanged;
        foreach (var region in regions) region.ChildNavigatorChanged += OnChildChanged;
        using var registration = superseded.Register(() => woken.TrySetResult());
        try
        {
            // A reload can have replaced the attempt, or the route can have been left, before anybody listened
            if (ReferenceEquals(entity.LoadTask, attempt) && !isLeft())
            {
                await Task.WhenAny(attempt, woken.Task).ConfigureAwait(true);
            }
        }
        finally
        {
            entity.Changed -= OnChanged;
            foreach (var region in regions) region.ChildNavigatorChanged -= OnChildChanged;
        }
    }

    /// <summary>
    /// Navigates the segments of the route one after another, each through the navigator of its own region.
    /// <paramref name="reached"/> is the page that the first step goes on from; it moves on with every step.
    /// <paramref name="isStartedOnScreen"/> tells whether the region of <paramref name="navigator"/> was on the screen
    /// when the navigation was started, and <paramref name="isSelection"/> whether the route is that of an item that was
    /// selected in the control, which gives no value of the page of the item.
    /// </summary>
    /// <exception cref="NotSupportedException">A segment of the route is of a kind that is not known.</exception>
    private static async ValueTask<NavigationResponse> NavigateSegmentsAsync(
        RouteNavigation navigation,
        Navigator navigator,
        object initiator,
        Routing.Route route,
        HistoryMode historyMode,
        NavigationMode mode,
        ReachedPage reached,
        bool isStartedOnScreen,
        bool isSelection = false
    )
    {
        // What the routes above hold is shared with this route: the handle of a building is the same for all its pages
        var above = navigator.Parent?.Route.Data ?? NavigationData.Empty;
        route = route with { Data = above.Union(route.Data) };
        var segmentsAbove = navigator.Parent?.Route.Segments ?? ImmutableArray<RouteSegmentInstance>.Empty;
        route = route.WithEntityHandles(navigator.ServiceProvider, segmentsAbove);

        var requested = RequestedRouteFromRoot(navigator, route);
        // The route of a failure starts at the root, also when the navigation started in a region below it: the steps of
        // this route come after the same pages as in the requested route
        var pagesBefore = requested.Segments.RemoveRange(requested.Segments.Length - route.Segments.Length, route.Segments.Length);
        Routing.Route FromRoot(Routing.Route steps) => new(pagesBefore.AddRange(steps.Segments), steps.Data) { Given = requested.Given };
        // A dialog can use the name of the data of a page for another value: the pages before the dialog get the value
        // of the page, and the dialog gets its own
        var (pagesData, dialogData) = route.SplitAtDialog(above, navigator.ServiceProvider, segmentsAbove);
        route = route with { Data = pagesData };
        NavigationSupersededResponse Superseded() => new(requested, navigator) { Mode = mode };
        NavigationFailedResponse Failed(Routing.Route routeSoFar, IReadOnlyList<string>? errors = null, Exception? error = null, bool denied = false)
        {
            // Repeating the navigation shows only what is not shown yet; the entity loads again if it failed
            ValueTask<NavigationResponse> Retry()
             => navigator.RootNavigator.NavigateToAsync(initiator, requested, navigation.ModeOfRetry(historyMode), NavigationMode.Refresh);

            var reasons = errors ?? Array.Empty<string>();
            return denied
                ? new NavigationDeniedResponse(routeSoFar, navigator, reasons) { Mode = mode, Errors = reasons, RequestedRoute = requested, Retry = Retry }
                : new NavigationFailedResponse(routeSoFar, navigator) { Mode = mode, Errors = reasons, Error = error, RequestedRoute = requested, Retry = Retry };
        }

        var currentNavigator = navigator;
        // The navigator of the dialog that this navigation opened
        Navigator? dialog = null;
        // The user closed the dialog before the page inside it was shown. Nothing failed: the page below it is shown
        NavigationSuccessfulResponse DialogClosed() => new(navigator.RootNavigator.ActualRoute, navigator) { Mode = mode };
        // The response when nobody waits for the rest of the route any more, or null
        NavigationResponse? Left()
        {
            if (navigation.IsSuperseded) return Superseded();
            if (dialog is not null && !ReferenceEquals(dialog.Parent?.ChildNavigator, dialog)) return DialogClosed();

            // A newer navigation can have replaced the page that this one goes on from, or the region that it goes on in
            var isReplaced = !reached.IsShown(isStartedOnScreen: false)
                || (isStartedOnScreen && !currentNavigator.IsOnScreen);
            return isReplaced ? Superseded() : null;
        }

        // The same for the request of a step, which asks it again after the rules and on the thread of the user interface
        bool HasLeft() => Left() is not null;

        // Empties the region of a page, which shows pages that the route does not have. The response when nobody waits
        // for the rest of the route any more or the region cannot be emptied, or null
        async ValueTask<NavigationResponse?> EmptyRegionAsync(Navigator region, string action)
        {
            // A region that shows no page has nothing to empty, also one that cannot be emptied, but it can have the
            // value that its page had before: it gets the route of its page
            if (region.Route.LastNamedSegment?.NameSegment == region.Region.Segment)
            {
                await region.Dispatcher.EnqueueAsync(() =>
                {
                    if (!HasLeft()) region.StartAt(currentNavigator.Route);
                });
                return Left();
            }

            // A dialog over what the region shows stays over the page, so a selector that keeps its item keeps the dialog.
            // Emptying the region would drop it from the route while it stays on the screen: it closes first, and the
            // region keeps what it shows when the dialog refuses to close
            if (await CloseDialogsOverAsync(region, HasLeft) is { } refusal)
                return Left() ?? Failed(currentNavigator.ActualRoute, [refusal]);

            switch (await TryEmptyAsync(region, HasLeft))
            {
                case null:
                    return Left() ?? Superseded();
                case false:
                    return Failed(currentNavigator.ActualRoute, [$"The region that shows '{region.Route.ToPath()}' cannot be emptied to {action}"]);
                default:
                    return null;
            }
        }

        // The steps of the page under a dialog whose entities the dialog is declared below: it is for these entities, so it
        // waits for them as a page there does, also when it is requested through a region above the page
        ImmutableArray<RouteSegmentInstance> StepsAroundDialog(RouteSegmentInstance step, Routing.Route page)
         => step is DialogSegmentInstance dialogStep
            ? [.. page.WithoutDialog().Segments.OfType<DataSegmentInstance>().Where(own => own.DataSegment.IsAbove(dialogStep.DialogSegment))]
            : [];

        var navigatableSegments = route.GetNavigatableSegments();
        NavigationResult result = default;
        for (int i = 0; i < navigatableSegments.Length; i++)
        {
            var segment = navigatableSegments[i];
            var stepIndex = route.Segments.IndexOf(segment);

            // A page below a data segment needs its entity: it is created after the entity has loaded, and the
            // navigation fails if the entity cannot be loaded. An entity that failed before is loaded again.
            var stepsBefore = route.Segments.Take(Math.Max(stepIndex, 0));
            var pageBelow = currentNavigator.LeafNavigator.Route;
            var stepsAroundDialog = StepsAroundDialog(segment, pageBelow);
            // Another page can take the place of the one that the dialog waits for
            NavigationResponse? LeftStep()
             => Left() ?? (stepsAroundDialog.All(step => currentNavigator.LeafNavigator.Route.Segments.Any(step.IsSameSegmentAs)) ? null : Superseded());
            var entities = EntitiesOf(segmentsAbove.Concat(stepsBefore), route.Data).Union(EntitiesOf(stepsAroundDialog, pageBelow.Data));
            foreach (var entity in entities.ToList())
            {
                if (entity.IsLoaded) continue;
                try
                {
                    // An attempt that failed before is loaded again here, and only here
                    var loading = entity.LoadAsync();
                    await navigator.RaiseEntityLoading(entity, loading);
                    while (LeftStep() is null && !entity.IsLoaded)
                    {
                        await WaitForAttemptAsync(entity, loading, currentNavigator, () => LeftStep() is not null, navigation.Superseded);
                        if (LeftStep() is not null || entity.IsLoaded) break;

                        // A reload that started meanwhile replaced the attempt, and the pages read the new one, also
                        // when it has failed already. LoadTask gives it without starting another. A change that woke this up
                        // and is over by now does not end the wait: no page below is created without the entity
                        var current = entity.LoadTask;
                        if (!ReferenceEquals(current, loading))
                        {
                            loading = current;
                            await navigator.RaiseEntityLoading(entity, loading);
                        }
                        else if (loading.IsCompleted)
                        {
                            break;
                        }
                    }

                    // An attempt that a reload replaced may never end, and then nobody waits for it
                    if (!entity.IsLoaded && loading.IsCompleted) await loading;
                }
#pragma warning disable CA1031 // Do not catch general exception types
                catch (Exception ex)
#pragma warning restore CA1031 // Do not catch general exception types
                {
                    // The load of a page that the user left is not reported
                    return LeftStep() ?? Failed(FromRoot(route.Take(Math.Max(stepIndex, 0))), error: ex);
                }
            }

            // The user went back or forward, closed the dialog or went on to another page meanwhile, so no more pages
            // are created and no dialog is opened
            if (LeftStep() is { } leftBefore) return leftBefore;

            // The user can have opened another page in the region meanwhile, through a control that was there before the
            // whole page was shown, and that page is the one that was asked for last
            if (i > 0 && segment is not DialogSegmentInstance && currentNavigator.OrderOfShownPage > navigation.Order) return Superseded();

            // The route of the page of this step, as the navigator will have it. It is taken before the page is shown:
            // a newer navigation can replace the page while it loads, and then the region below it is not the one that
            // the rest of the route is for. The page of a dialog is a navigator of its own, which nobody can replace
            Routing.Route? shown = null;
            try
            {
                switch (segment)
                {
                    case NameSegmentInstance nameSegmentInstance:
                        var nameRequest = new NameSegmentNavigationRequest(initiator, nameSegmentInstance.NameSegment, route)
                        {
                            Superseded = navigation.Superseded,
                            Order = navigation.Order,
                            IsLeft = HasLeft,
                            IsMove = mode is NavigationMode.Back or NavigationMode.Forward
                        };
                        shown = currentNavigator.RouteOf(nameRequest);
                        result = await currentNavigator.NavigateAsync(nameRequest);
                        break;
                    case DataSegmentInstance dataSegmentInstance:
                        // The route holds the handle of the entity, so the navigator creates the page with the shared handle
                        var dataRequest = new PrimitiveDataSegmentNavigationRequest(initiator, dataSegmentInstance.DataSegment, dataSegmentInstance.Primitive, route)
                        {
                            Superseded = navigation.Superseded,
                            Order = navigation.Order,
                            IsLeft = HasLeft,
                            IsMove = mode is NavigationMode.Back or NavigationMode.Forward
                        };
                        shown = currentNavigator.RouteOf(dataRequest);
                        result = await currentNavigator.NavigateAsync(dataRequest);
                        if (result.Success)
                            route = route with { Data = result.Request.Route.Data };
                        break;

                    case DialogSegmentInstance dialogSegmentInstance:
                        // The dialog and the pages inside it get the values of the dialog and of the pages under it
                        route = route.OpenedOver(stepIndex, currentNavigator.LeafNavigator.Route, above, dialogData, navigator.ServiceProvider);
                        var parentSegment =
                            i > 0 ?
                            navigatableSegments[i - 1].Segment :
                            navigator.Region.Segment;
                        result = await currentNavigator.NavigateAsync(
                            new DialogSegmentNavigationRequest(initiator, dialogSegmentInstance.DialogSegment, parentSegment, route)
                            {
                                Superseded = navigation.Superseded,
                                Order = navigation.Order,
                                IsLeft = HasLeft,
                                DataStep = stepIndex + 1 < route.Segments.Length ? route.Segments[stepIndex + 1] as DataSegmentInstance : null
                            }
                        );
                        if (result.Success)
                        {
                            // The dialog is over the innermost region, which can be below the one that it was requested
                            // through. The region inside the dialog is taken below, as the one inside a page: it is
                            // attached already, because the dialog has loaded
                            dialog = currentNavigator.ChildNavigator;
                            while (dialog is not null && !ReferenceEquals(dialog.Region.Segment, dialogSegmentInstance.DialogSegment))
                            {
                                dialog = dialog.ChildNavigator;
                            }

                            if (dialog is null) return DialogClosed();
                            currentNavigator = dialog;
                            // The page of a dialog is the one that its own navigator shows, which the navigator of the page
                            // below it did not number
                            result = result with { ShownPage = dialog.ShownPage };
                        }
                        break;
                    default:
                        throw new NotSupportedException("Unknown segment type.");
                }
            }
            catch (Exception ex)
            {
                // The failure of a page that the user left is not reported
                if (Left() is { } leftMeanwhile) return leftMeanwhile;
                navigation.ThrownStep = Failed(FromRoot(route.TrimTill(segment)), error: ex);
                throw;
            }

            if (!result.Success)
            {
                if (Left() is { } leftMeanwhile) return leftMeanwhile;
                // Left() looks at the page that the step went on from. The page of this step can have been replaced in its
                // own region before its view was loaded, or that region was emptied, and then its failure is not reported either
                if (result.IsReplaced) return Superseded();
                return Failed(FromRoot(route.TrimTill(segment)), result.Errors, denied: result.IsDenied);
            }

            // Nobody waited for the page any more when it was created, so the region shows something newer
            if (result.ShownPage is not { } shownPage) return Left() ?? Superseded();

            navigation.HasShownStep = true;
            // Child navigator is created after UI is created and attached to a visual tree
            shown ??= currentNavigator.Route;
            // The region gave the page its number when it recorded it, which a newer navigation that shows the page again
            // at the same route changes. A page that was shown already, as the item of a selector, keeps its number
            reached.MoveTo(currentNavigator, shown, result.ShownPage);
            await currentNavigator.WaitForVisualTreeAsync();
            if (i + 1 >= navigatableSegments.Length || navigatableSegments[i + 1] is DialogSegmentInstance)
            {
                var child = currentNavigator.ChildNavigator;
                // A page that a selector shows again still shows what it showed when it was hidden, and the dialog of the
                // route is opened over the page, not over that. Pages of another value of the page are not the pages of
                // the route, whatever follows
                var isDialogNext = i + 1 < navigatableSegments.Length;
                if (child is not null
                    && (ShowsOtherValue(child, currentNavigator, isSelection)
                        || (isDialogNext
                            && child.Route.Segments.Length > currentNavigator.Route.Segments.Length
                            && IsInRestoredRegion(child))))
                {
                    var action = isDialogNext
                        ? $"open '{navigatableSegments[i + 1].Segment.Name}'"
                        : $"show '{currentNavigator.Route.ToPath()}'";
                    if (await EmptyRegionAsync(child, action) is { } notEmptied) return notEmptied;
                }

                currentNavigator = child ?? currentNavigator;
            }
            else if (await currentNavigator.WaitForChildNavigatorAsync(shown, result.ShownPage, isStartedOnScreen, navigation.Superseded) is { } childNavigator)
            {
                // The page below replaces what the region shows, unless the region has it already, as the item of a selector
                // does, and then everything below the item stays
                if (ShowsOtherValue(childNavigator, currentNavigator, isSelection)
                    && await EmptyRegionAsync(childNavigator, $"show '{currentNavigator.Route.ToPath()}'") is { } notEmptied)
                    return notEmptied;

                currentNavigator = childNavigator;
            }
            else
            {
                if (Left() is { } leftMeanwhile) return leftMeanwhile;
                if (IsRegionWaitGivenUp(currentNavigator, shown, result.ShownPage, isStartedOnScreen, navigation)) return Superseded();

                // The next page would replace this one in its region
                return Failed(currentNavigator.ActualRoute, [NoRegionError(currentNavigator.ActualRoute, navigatableSegments[i + 1])]);
            }
        }

        return Left() ?? new NavigationSuccessfulResponse(currentNavigator.ActualRoute, navigator) { Mode = mode };
    }

    /// <summary>
    /// Empties a region on the thread of the user interface. Whether the user went on is asked there: a later move or a
    /// newer navigation may have shown its page while this one waited for the thread, or opened a dialog over the
    /// region. The dialogs are closed before, and emptying the region under one that opened after that would drop it from
    /// the route while it stays on the screen.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> if the region is empty, <see langword="false"/> if it cannot be emptied, and
    /// <see langword="null"/> if the navigation was given up or a dialog is open over the region.
    /// </returns>
    private static async ValueTask<bool?> TryEmptyAsync(Navigator region, Func<bool> isGivenUp)
     => await region.Dispatcher.EnqueueAsync(() => isGivenUp() || region.DialogsBelow() is { Count: > 0 } ? (bool?)null : region.TryClear());

    /// <summary>
    /// Closes the dialogs over a region that is to be emptied, on the thread of the user interface, where a dialog closes.
    /// Whether the user went on is asked there.
    /// </summary>
    /// <param name="region">The navigator of the region.</param>
    /// <param name="isGivenUp">Tells whether nobody waits for the navigation any more.</param>
    /// <returns>
    /// Why a dialog stays open, or <see langword="null"/> if no dialog is open over the region, all of them are closed or
    /// the navigation was given up.
    /// </returns>
    private static async ValueTask<string?> CloseDialogsOverAsync(Navigator region, Func<bool> isGivenUp)
     => await region.Dispatcher.EnqueueAsync(() => !isGivenUp() && region.DialogsBelow() is { Count: > 0 } dialogs
            ? Navigator.CloseDialogsAsync(dialogs)
            : new ValueTask<string?>((string?)null));

    /// <summary>
    /// Gets a value that tells whether a region still shows what it showed when a selector hid the page around it. The
    /// selector marks only the region that it finds again, and a page inside that region that is shown already is
    /// skipped, so the regions inside it are not marked themselves.
    /// </summary>
    /// <param name="region">The navigator of the region.</param>
    /// <returns><see langword="true"/> if the region or a region around it is restored.</returns>
    private static bool IsInRestoredRegion(Navigator region)
    {
        // A dialog was opened over the pages, so no selector has kept what it shows
        for (var current = region; current is not (null or IDialogNavigator); current = current.Parent)
        {
            if (current.IsRestored) return true;
        }

        return false;
    }

    /// <summary>
    /// Gets a value that tells whether the region of a page still has another value of the page than the page has, for
    /// example the value 1 when the page is shown for the value 2 or without a value, after a selector hid the page or
    /// while its item stays selected. The pages that the region shows for that value are not those of the route that shows
    /// the page, and nothing says that they will be replaced. A route cannot leave out a mandatory value, and the
    /// selection of an item in the control gives none: the region keeps the value that it has then. A dialog over the page
    /// is not a page inside it, and it stays.
    /// </summary>
    /// <param name="region">The navigator of the region inside the page.</param>
    /// <param name="page">The navigator of the region that shows the page.</param>
    /// <param name="isSelection">Whether the page is shown because its item was selected in the control.</param>
    /// <returns><see langword="true"/> if the region has another value of the page.</returns>
    private static bool ShowsOtherValue(Navigator region, Navigator page, bool isSelection)
    {
        if (region is IDialogNavigator) return false;

        var length = page.Route.Segments.Length;
        return region.Route.CommonPrefixLength(page.Route) < length
            || (!isSelection
                && region.Route.Segments.Length > length
                && region.Route.Segments[length] is DataSegmentInstance { DataSegment.IsMandatory: false });
    }

    /// <summary>
    /// Gets a value that tells whether a wait for the region inside a page that ended without a region was given up:
    /// the navigation was superseded, a newer navigation has replaced the page or emptied its region, or a dialog was
    /// opened over the page. Nobody waits for what is below the page then. Otherwise the page has attached no region in
    /// <see cref="NavigationOptions.RegionTimeout"/>.
    /// </summary>
    /// <param name="page">The navigator of the region that shows the page.</param>
    /// <param name="shown">The route from the root to the page.</param>
    /// <param name="shownPage">The number that the region gave the page (see <see cref="Navigator.ShownPage"/>).</param>
    /// <param name="isStartedOnScreen">Whether the navigation that waited was started on the screen.</param>
    /// <param name="navigation">The navigation that waited.</param>
    /// <returns><see langword="true"/> if the navigation is given up rather than failed.</returns>
    private static bool IsRegionWaitGivenUp(Navigator page, Routing.Route shown, long shownPage, bool isStartedOnScreen, RouteNavigation navigation)
     => navigation.IsSuperseded || !page.IsShowing(shown, shownPage, isStartedOnScreen) || page.ChildNavigator is IDialogNavigator;

    /// <summary>
    /// Gets the reason of a navigation that fails because its page has attached no region in time.
    /// </summary>
    /// <param name="page">The route from the root to the page.</param>
    /// <param name="next">The step that the region would show.</param>
    /// <returns>The reason.</returns>
    private static string NoRegionError(Routing.Route page, RouteSegmentInstance next)
     => $"The page '{page.ToPath()}' has no region to show '{next.Segment.Name}'";

    /// <summary>
    /// Navigates to a whole route, starting at the first navigator whose segment does not show what the route
    /// needs. The shell, the layout and the other pages that are already right stay as they are.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Going back and forward, the browser buttons and the links use it: they know the route from the root to the page,
    /// not the navigator that has to change. A dialog that is open and not part of the route is closed first.
    /// </para>
    /// <para>
    /// When the route ends above what is shown, the region below its last page is emptied (see
    /// <see cref="Navigator.TryClearContent"/>); a region that cannot be emptied fails the navigation. A route without
    /// segments names no page and is refused.
    /// </para>
    /// <para>
    /// The rules are asked about the whole route before anything changes, also when only its last page changes or the
    /// region below it is emptied. They are not asked when the route only closes dialogs, as the page below them is
    /// shown already.
    /// </para>
    /// <para>
    /// Going back or forward before the navigation ends gives it up, and the response is a
    /// <see cref="NavigationSupersededResponse"/>. So does a newer navigation that replaces a page that the route keeps
    /// while the rules are asked or the dialogs close: the rest of the route is for the page that is gone.
    /// </para>
    /// <para>
    /// Closing the dialogs and showing the rest of the route are one navigation, so the change of the route is announced
    /// once, also when the route only closes a dialog. <see cref="INavigationStatus"/> announces the start and the end
    /// of the whole route, also when it is refused before anything changes. Nothing is announced when the route is
    /// shown already.
    /// </para>
    /// </remarks>
    /// <param name="navigator">Any navigator of the window.</param>
    /// <param name="initiator">The object that starts the navigation.</param>
    /// <param name="target">The route from the root to the page.</param>
    /// <param name="historyMode">What the navigation does to the history.</param>
    /// <param name="mode">How the navigation was started.</param>
    /// <returns>The response of the navigation.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="navigator"/> or <paramref name="target"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// A dialog of the route has no view, or no navigator is registered for its view.
    /// </exception>
    /// <exception cref="NotSupportedException">A segment of the route is of a kind that is not known.</exception>
    public static async ValueTask<NavigationResponse> NavigateToAsync(
        [NotNull] this Navigator navigator,
        object initiator,
        Routing.Route target,
        HistoryMode historyMode = HistoryMode.Push,
        NavigationMode mode = NavigationMode.New
    )
    {
        navigator = navigator ?? throw new ArgumentNullException(nameof(navigator));
        target = target ?? throw new ArgumentNullException(nameof(target));

        return await ShowRouteAsync(navigator.RootNavigator, initiator, target, historyMode, mode, isAnnounced: true);
    }

    /// <summary>
    /// Navigates to a whole route. A navigation that does more than show the route announces itself, and then the route
    /// is not announced.
    /// </summary>
    private static async ValueTask<NavigationResponse> ShowRouteAsync(
        Navigator root,
        object initiator,
        Routing.Route target,
        HistoryMode historyMode,
        NavigationMode mode,
        bool isAnnounced,
        RouteNavigation? move = null
    )
    {
        if (target.Segments.IsEmpty)
            return new NavigationFailedResponse(root.ActualRoute, root) { Mode = mode, Errors = ["A route without segments names no page to show"] };

        var chain = new List<Navigator>();
        for (Navigator? current = root; current is not null; current = current.ChildNavigator)
        {
            chain.Add(current);
        }

        // The first navigator that does not show its step of the target has to navigate
        var changed = 0;
        var lengthBefore = 0;
        while (changed < chain.Count)
        {
            var length = chain[changed].Route.Segments.Length;
            if (length <= lengthBefore || chain[changed].Route.CommonPrefixLength(target) < length) break;
            // A value belongs to the step of its page, so a navigator whose page lacks the value that the target gives
            // it does not show its step yet. The route goes through that navigator, not below it
            if (length < target.Segments.Length && target.Segments[length] is DataSegmentInstance) break;
            lengthBefore = length;
            changed++;
        }

        // What the route still needs after the steps that are shown; none if the target is not longer than what is shown
        var tail = lengthBefore >= target.Segments.Length
            ? ImmutableArray<RouteSegmentInstance>.Empty
            : target.Segments[lengthBefore..];

        // A dialog that is open must not stay over the pages that change
        var dialogs = chain.Skip(changed).Where(current => current is IDialogNavigator).Reverse().ToList();

        // When the target ends above what is shown, the first region below its pages still shows another page
        var extra = tail.IsEmpty && changed < chain.Count && chain[changed] is not IDialogNavigator
            && chain[changed].Route.Segments.Length > lengthBefore
                ? chain[changed]
                : null;

        // The route is shown already, so nothing changes and nothing is announced; a reset still clears the history
        if (tail.IsEmpty && dialogs.Count == 0 && extra is null && historyMode != HistoryMode.Reset)
            return new NavigationSuccessfulResponse(root.ActualRoute, root) { Mode = mode };

        // When every navigator shows its step, or the navigator that has to change is a dialog that was closed, the
        // route goes on below the last page. A dialog can be shown there, and another page only when the region of the
        // last page is still to be attached.
        var hasNoRegion = changed >= chain.Count || chain[changed] is IDialogNavigator;
        var start = hasNoRegion ? chain[Math.Max(changed - 1, 0)] : chain[changed];

        // The region that is emptied is taken before anything is waited for too: a newer navigation can show another page
        // there while the rules are asked. The dialogs over it are closed by this navigation
        var emptied = extra?.ActualRoute.WithoutDialog();

        // The rest of the route goes below the last page that shows its step of the target. That page is taken before
        // anything is waited for: a newer navigation can replace it while the rules are asked. The rest goes on from it,
        // also a dialog, which is opened over it, and every step of the rest moves on to the page that the step shows
        var reached = new ReachedPage(changed > 0 ? chain[changed - 1] : null);

        ValueTask<NavigationResponse> Retry() => root.NavigateToAsync(initiator, target, historyMode, NavigationMode.Refresh);
        NavigationFailedResponse Failed(string error)
         => new(root.ActualRoute, root) { Mode = mode, Errors = [error], RequestedRoute = target, Retry = Retry };

        // Closing the dialogs and showing the rest are one navigation, also when only dialogs close: the change is
        // announced once, after both
        return await root.RunAsNavigationAsync(historyMode, mode, async navigation =>
        {
            // The steps below are asked about the route in their own region only, without the pages that stay above it,
            // and nobody asks about a region that is emptied, so the rules are asked about the whole route here. They
            // are asked before anything changes: a dialog that is closed is gone also when the page behind it is
            // refused. A navigation that only closes dialogs leaves a page that was allowed when it was shown
            var rules = extra is not null || !tail.IsEmpty
                ? await root.IsAllowedToNavigateAsync(target)
                : null;

            // A newer navigation can have replaced the page that the move has reached, at first the one that it keeps, or
            // the one in the region to empty, and then nothing of the target goes over the newer page, and nothing is
            // emptied for it
            bool IsReplaced() => !reached.IsShown(isStartedOnScreen: true)
                || (emptied is not null && !extra!.ActualRoute.WithoutDialog().IsSameLocationAs(emptied));
            bool IsGivenUp() => navigation.IsSuperseded || IsReplaced();

            // The user went back or forward or on to another page while the rules were asked, so what they answered does
            // not matter any more
            if (IsGivenUp()) return new NavigationSupersededResponse(target, root) { Mode = mode };

            if (rules is { IsAllowed: false })
                return new NavigationDeniedResponse(root.ActualRoute, root, rules.Reasons)
                {
                    Mode = mode,
                    Errors = rules.Reasons,
                    RequestedRoute = target,
                    Retry = Retry
                };

            // A dialog closes on its control, so on the thread of the user interface. One that refuses to close stays over
            // its page, and then nothing below it changes. A later move in the history can have given this navigation up
            // while it waited for that thread, and the move may keep the dialog
            if (dialogs.Count > 0
                && await root.Dispatcher.EnqueueAsync(() => navigation.IsSuperseded
                    ? new ValueTask<string?>((string?)null)
                    : Navigator.CloseDialogsAsync(dialogs)) is { } reason)
            {
                return navigation.IsSuperseded
                    ? new NavigationSupersededResponse(target, root) { Mode = mode }
                    : Failed(reason);
            }

            // A page that the target does not have must not stay, or the history would show another page than the
            // screen
            async ValueTask<NavigationResponse> EmptyAsync(Navigator region)
            {
                var isEmptied = await TryEmptyAsync(region, IsGivenUp);
                return isEmptied switch
                {
                    true => new NavigationSuccessfulResponse(root.ActualRoute, root) { Mode = mode },
                    false => Failed($"The region that shows '{region.Route.ToPath()}' cannot be emptied to show '{target.ToPath()}'"),
                    null => new NavigationSupersededResponse(target, root) { Mode = mode }
                };
            }

            // A selector shows a page again with everything that the page showed when it was hidden, which can go
            // further than the target. A dialog over the page gives that back when it closes, also the region that the
            // page attached and filled while the dialog was open. What such a region shows below the given number of
            // steps of the target is emptied
            async ValueTask<NavigationResponse?> EmptyKeptAsync(int length)
            {
                var isKept = false;
                for (var region = root.ChildNavigator; region is not null; region = region.ChildNavigator)
                {
                    isKept |= region.IsRestored;
                    if (isKept
                        && region.Route.Segments.Length > length
                        && region.Route.CommonPrefixLength(target) >= length)
                        return await EmptyAsync(region);
                }

                return null;
            }

            async ValueTask<NavigationResponse> ShowRestAsync()
            {
                // The user went back or forward or on to another page while the dialogs closed
                if (IsGivenUp()) return new NavigationSupersededResponse(target, root) { Mode = mode };

                if (tail.IsEmpty)
                {
                    return extra is null
                        ? await EmptyKeptAsync(target.Segments.Length) ?? new NavigationSuccessfulResponse(root.ActualRoute, root) { Mode = mode }
                        : await EmptyAsync(extra);
                }

                // A dialog of the target is opened over the page, not over what the page shows again below it
                if (tail[0].IsDialog && await EmptyKeptAsync(lengthBefore) is { Success: false } notEmptied) return notEmptied;

                var current = start;
                if (hasNoRegion && !tail[0].IsDialog)
                {
                    var shown = start.Route;
                    var shownPage = start.ShownPage;
                    if (await start.WaitForChildNavigatorAsync(shown, shownPage, isStartedOnScreen: true, navigation.Superseded) is not { } childNavigator)
                    {
                        return IsRegionWaitGivenUp(start, shown, shownPage, isStartedOnScreen: true, navigation)
                            ? new NavigationSupersededResponse(target, root) { Mode = mode }
                            : Failed(NoRegionError(shown, tail[0]));
                    }

                    current = childNavigator;
                }

                var data = changed == 0 ? target.Data : target.Data.SharedWith(chain[changed - 1].Route, tail).WithoutHandlesUnderOthers(tail);
                // What the caller gave a dialog stays over what the pages that stay hold, as when the dialog was opened,
                // so the handles that were made with it are kept. Pages that are shown again keep their own values
                if (tail is [{ IsDialog: true }, ..]) data = data.Union(target.Given);
                // A move shows its route on the screen, from the page that it keeps
                var rest = await NavigateSegmentsAsync(navigation, current, initiator, new Routing.Route(tail, data) { Given = target.Given }, historyMode, mode, reached, isStartedOnScreen: true);
                if (!rest.Success) return rest;

                return await EmptyKeptAsync(target.Segments.Length) ?? rest;
            }

            try
            {
                return await ShowRestAsync();
            }
            finally
            {
                if (move is not null) move.HasShownStep |= navigation.HasShownStep;
            }
        }, announced: isAnnounced ? target : null);
    }

    // Runs the steps, which can close the dialogs over the navigator and the regions inside it. When they fail after
    // that, the history must not stay at the entry of a dialog that is closed
    private static async ValueTask<NavigationResponse> LeavingClosedDialogsAsync(
        Navigator navigator,
        RouteNavigation navigation,
        Func<RouteNavigation, ValueTask<NavigationResponse>> steps
    )
    {
        var dialogs = navigator.DialogsBelow();
        NavigationResponse? response = null;
        try
        {
            return response = await steps(navigation);
        }
        finally
        {
            // A dialog that refused to close stays, and so does its entry. A newer navigation that has replaced the page
            // records its own page after the entry of the dialog
            var closed = response is { Success: true } || (response is NavigationSupersededResponse && navigation.IsFollowed)
                ? []
                : dialogs.Where(dialog => !ReferenceEquals(dialog.Parent?.ChildNavigator, dialog)).ToList();
            if (closed.Count > 0)
            {
                // The opening of a dialog may still wait to be recorded
                var root = navigator.RootNavigator;
                await root.ServiceProvider.GetRequiredService<IRouteUpdater>().PublishPendingAsync(root);
                if (!navigation.IsSuperseded) closed.ForEach(DialogHistory.UpdateHistory);
            }
        }
    }

    /// <summary>
    /// Runs the steps as one navigation of the window: the navigations that the steps start are part of it, so the
    /// history is updated and the change of the route is announced once, after the last step.
    /// </summary>
    /// <param name="navigator">Any navigator of the window.</param>
    /// <param name="historyMode">What the navigation does to the history.</param>
    /// <param name="mode">How the navigation was started.</param>
    /// <param name="steps">The steps, which get the navigation and give its response.</param>
    /// <param name="supersedes">Whether the navigations that have not ended are given up.</param>
    /// <param name="announced">
    /// The route whose start and end <see cref="INavigationStatus"/> announces, or <see langword="null"/> if the steps
    /// announce what they navigate, or navigate nothing.
    /// </param>
    /// <param name="destination">
    /// The entry of the history that the steps go to, or <see langword="null"/> if they are no move in the history.
    /// </param>
    /// <returns>The response of the steps.</returns>
    internal static async ValueTask<NavigationResponse> RunAsNavigationAsync(
        this Navigator navigator,
        HistoryMode historyMode,
        NavigationMode mode,
        Func<RouteNavigation, ValueTask<NavigationResponse>> steps,
        bool supersedes = false,
        Routing.Route? announced = null,
        JournalEntry? destination = null
    )
    {
        var root = navigator.RootNavigator;
        var before = root.ActualRoute;
        var navigation = root.ServiceProvider.GetRequiredService<IRouteUpdater>().StartNavigation(root, historyMode, mode, supersedes, destination);
        NavigationResponse? response = null;
        Exception? error = null;
        try
        {
            // Inside the try, so that a listener that fails does not leave the navigation open: an open navigation
            // keeps the history and the announcements of every route after it waiting for it
            if (announced is not null) await navigator.RaiseNavigationStarted(announced);
            response = await LeavingClosedDialogsAsync(navigator, navigation, steps);
            return response;
        }
        catch (Exception ex)
        {
            error = ex;
            throw;
        }
        finally
        {
            response ??= navigation.ThrownStep is { } thrown && ReferenceEquals(thrown.Error, error)
                ? thrown
                : new NavigationFailedResponse(announced ?? root.ActualRoute, navigator) { Mode = mode, Error = error };
            // Read before the listeners of the end run: one of them can start another navigation, and the pages that it
            // creates are not what this one showed
            var shown = navigation.ReadShown();
            // The first pages of the route can be on the screen although a later one failed, and then the history gets them
            if (response is NavigationFailedResponse) navigation.SetShownPart(before, shown.Route);
            // The listeners hear of the end after what was shown waits to be recorded
            Func<ValueTask>? announceEnd = announced is null ? null : () => navigator.RaiseNavigationCompleted(response);
            await navigation.CompleteAsync(response, shown, announceEnd);
        }
    }

    /// <summary>
    /// Goes back in the history of the window.
    /// </summary>
    /// <param name="navigator">Any navigator of the window.</param>
    /// <param name="initiator">The object that starts the navigation.</param>
    /// <param name="steps">The number of the entries to go back.</param>
    /// <returns>The response of the navigation; a failure if there is no entry to go back to.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="navigator"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="steps"/> is less than 1.</exception>
    /// <exception cref="InvalidOperationException">
    /// A dialog of the entry has no view, or no navigator is registered for its view.
    /// </exception>
    /// <exception cref="NotSupportedException">A segment of the entry is of a kind that is not known.</exception>
    public static ValueTask<NavigationResponse> GoBackAsync([NotNull] this Navigator navigator, object initiator, int steps = 1)
     => navigator.GoAsync(initiator, -AtLeastOne(steps));

    /// <summary>
    /// Goes forward in the history of the window.
    /// </summary>
    /// <param name="navigator">Any navigator of the window.</param>
    /// <param name="initiator">The object that starts the navigation.</param>
    /// <param name="steps">The number of the entries to go forward.</param>
    /// <returns>The response of the navigation; a failure if there is no entry to go forward to.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="navigator"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="steps"/> is less than 1.</exception>
    /// <exception cref="InvalidOperationException">
    /// A dialog of the entry has no view, or no navigator is registered for its view.
    /// </exception>
    /// <exception cref="NotSupportedException">A segment of the entry is of a kind that is not known.</exception>
    public static ValueTask<NavigationResponse> GoForwardAsync([NotNull] this Navigator navigator, object initiator, int steps = 1)
     => navigator.GoAsync(initiator, AtLeastOne(steps));

    private static int AtLeastOne(int steps)
     => steps >= 1 ? steps : throw new ArgumentOutOfRangeException(nameof(steps), steps, "A move goes by at least one entry.");

    /// <summary>
    /// Moves in the history of the window and shows the page of the entry that it reaches. The position moves only
    /// after the page was shown, so a failure leaves the history where it was, unless the first pages of the entry are on
    /// the screen by then: the position moves to the entry in that case, as in a browser. The change of the route is
    /// announced once, after the position moved. The navigations that are still under way are given up, and a move that
    /// starts while another one is under way is counted from the entry that the other one goes to.
    /// </summary>
    /// <param name="navigator">Any navigator of the window.</param>
    /// <param name="initiator">The object that starts the navigation.</param>
    /// <param name="delta">The number of the entries to move; negative goes back.</param>
    /// <returns>The response of the navigation; a failure if there is no entry at the new position.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="navigator"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// A dialog of the entry has no view, or no navigator is registered for its view.
    /// </exception>
    /// <exception cref="NotSupportedException">A segment of the entry is of a kind that is not known.</exception>
    public static async ValueTask<NavigationResponse> GoAsync([NotNull] this Navigator navigator, object initiator, int delta)
    {
        var root = (navigator ?? throw new ArgumentNullException(nameof(navigator))).RootNavigator;
        var mode = delta < 0 ? NavigationMode.Back : NavigationMode.Forward;
        // The move starts from a history that has the pages that are shown already, also one that was opened while an
        // older navigation is still under way, which this move gives up
        var updater = root.ServiceProvider.GetRequiredService<IRouteUpdater>();
        await updater.PublishPendingAsync(root, isOpenIncluded: true);
        // A move that starts before the one before it has shown its page goes on from the entry of that one, as in a browser
        if (delta == 0 || root.Journal.EntryAt(delta, updater.DestinationOf(root)) is not { } entry)
            return new NavigationFailedResponse(root.ActualRoute, root) { Mode = mode, Errors = ["The history has no entry to go to"] };

        return await root.GoToEntryAsync(initiator, entry, mode);
    }

    /// <summary>
    /// Shows the page of the entry and moves the position of the history to it.
    /// </summary>
    /// <param name="root">The root navigator of the window.</param>
    /// <param name="initiator">The object that starts the navigation.</param>
    /// <param name="entry">The entry.</param>
    /// <param name="mode">Whether the entry is before or after the current one.</param>
    /// <param name="announce">
    /// Announces the move of the position after it was made, instead of the history itself. The argument is
    /// <see langword="null"/> if there is nothing to announce: the position was at the entry already, or the history
    /// dropped the entry while its page was shown.
    /// </param>
    /// <param name="onSuperseded">
    /// Runs when a later move in the history gives this one up before the position has moved. It runs once, as soon as
    /// the later move starts, while the page of this one may still load.
    /// </param>
    /// <returns>The response of the navigation.</returns>
    internal static async ValueTask<NavigationResponse> GoToEntryAsync(
        this Navigator root,
        object initiator,
        JournalEntry entry,
        NavigationMode mode,
        Action<JournalChangedEventArgs?>? announce = null,
        Action? onSuperseded = null
    )
    {
        // The move of the position is part of the navigation, so the change of the route is announced once and after
        // the move: whoever listens sees the entry of the page that is shown
        var before = root.ActualRoute;
        return await root.RunAsNavigationAsync(HistoryMode.Skip, mode, async navigation =>
        {
            // Either the position moves or a later move gives this one up, whichever comes first
            var isSettled = 0;
            void GiveUp()
            {
                if (Interlocked.Exchange(ref isSettled, 1) == 0) onSuperseded?.Invoke();
            }

            // Moves the position to the entry, unless a later move has given this one up
            bool TryMovePosition()
            {
                // Checked and moved in one step, so that a later move cannot start between them
                JournalChangedEventArgs? moved = null;
                var isFound = false;
                var isCommitted = navigation.TryCommit(() =>
                {
                    isSettled = 1;
                    isFound = root.Journal.TryMoveQuietlyTo(entry.Id, out moved);
                });
                if (!isCommitted)
                {
                    // The later move has started, and the token may not have said so yet
                    GiveUp();
                    return false;
                }

                if (announce is null) navigation.AnnounceMove(moved);
                else announce(moved);
                // While the page of the entry was shown, the user can have closed its dialog, and the history can have
                // dropped the entry; the page is recorded as a new one then
                if (isFound) DialogHistory.LeaveClosedDialog(root, entry);
                else navigation.RecordShownRoute();
                return true;
            }

            // Whether the move failed after the first pages of the entry were shown. The position moves to the entry then,
            // as in a browser, because the page from before the move is not on the screen any more. The history of a
            // browser shows that page again instead
            bool IsOpenedPartly()
            {
                if (announce is not null) return false;

                navigation.SetShownPart(before, root.ActualRoute);
                return navigation.ShownPart is not null;
            }

            using var registration = navigation.Superseded.Register(GiveUp);
            NavigationResponse response;
            try
            {
                response = await ShowRouteAsync(root, initiator, entry.Route, HistoryMode.Skip, mode, isAnnounced: false, navigation);
            }
            catch
            {
                if (!navigation.IsSuperseded && IsOpenedPartly()) TryMovePosition();
                throw;
            }

            // A later move gave this one up, so the position is its business
            if (navigation.IsSuperseded) return new NavigationSupersededResponse(entry.Route, root) { Mode = mode };

            var isAtEntry = response.Success || (response is NavigationFailedResponse && IsOpenedPartly());
            if (isAtEntry && !TryMovePosition()) return new NavigationSupersededResponse(entry.Route, root) { Mode = mode };

            // The retry goes to the entry that failed, wherever the position is by then
            return response is NavigationFailedResponse failed
                ? failed with { Retry = () => root.RetryEntryAsync(initiator, entry.Id, mode) }
                : response;
        }, supersedes: true, announced: entry.Route, destination: entry);
    }

    private static ValueTask<NavigationResponse> RetryEntryAsync(this Navigator root, object initiator, long id, NavigationMode mode)
     => root.Journal.Entries.FirstOrDefault(entry => entry.Id == id) is { } found
        ? root.GoToEntryAsync(initiator, found, mode)
        : new(new NavigationFailedResponse(root.ActualRoute, root) { Mode = mode, Errors = ["The history no longer has the entry"] });

    /// <summary>
    /// Asks the page that is shown to load its data again: the innermost page in the region of the navigator or below
    /// it, outside a dialog, that implements <see cref="IRefreshable"/> itself or through its view model.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A tab of a page has no view of its own, so the page around it answers. The page is never created again: a page
    /// that does not implement <see cref="IRefreshable"/> stays as it is.
    /// </para>
    /// </remarks>
    /// <param name="navigator">
    /// The navigator whose region shows the page, or the navigator of a region around it.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if the command of the page ran; <see langword="false"/> if no page implements
    /// <see cref="IRefreshable"/>, its command cannot run now, or the navigator is a region of a dialog.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="navigator"/> is <see langword="null"/>.</exception>
    public static bool TryRefreshPage([NotNull] this Navigator navigator)
    {
        navigator = navigator ?? throw new ArgumentNullException(nameof(navigator));

        // A region inside a dialog shows a page of the dialog, not the page
        for (var parent = navigator.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is IDialogNavigator) return false;
        }

        // The regions from the navigator down to the page that is shown; a dialog and what it shows are not the page
        var chain = new List<Navigator>();
        for (Navigator? current = navigator; current is not null and not IDialogNavigator; current = current.ChildNavigator)
        {
            chain.Add(current);
        }

        for (var index = chain.Count - 1; index >= 0; index--)
        {
            if (RefreshableOf(chain[index].Content) is { } refreshable)
            {
                var command = refreshable.RefreshCommand;
                if (!command.CanExecute(null)) return false;
                command.Execute(null);
                return true;
            }
        }

        return false;
    }

    private static IRefreshable? RefreshableOf(object? content)
     => content switch
        {
            IRefreshable refreshable => refreshable,
            FrameworkElement { DataContext: IRefreshable refreshable } => refreshable,
            _ => null
        };

    /// <summary>
    /// Finds the segment among the nested segments of the region of the navigator.
    /// </summary>
    /// <typeparam name="TSegment">The type of the segment to find.</typeparam>
    /// <param name="navigator">The navigator whose region is searched.</param>
    /// <param name="filter">Selects the nested segments of the type.</param>
    /// <param name="segmentName">The name of the segment.</param>
    /// <returns>The segment, or <see langword="null"/> if there is none.</returns>
    public static TSegment? FindNestedSegmentToNavigateCore<TSegment>([NotNull] this Navigator navigator, Func<ImmutableArray<NameSegment>, IEnumerable<TSegment>> filter, string segmentName)
        where TSegment : NameSegment
    {
        NameSegment segment = navigator.Region.Segment;
        ImmutableArray<NameSegment> nested;
        if (segment.DataSegment is DataSegment dataSegment)
            nested = dataSegment.Nested;
        else
            nested = segment.Nested;

        return filter(nested).FirstOrDefault(x => x.Name == segmentName);
    }

    /// <summary>
    /// Finds the named segment among the nested segments of the region of the navigator.
    /// </summary>
    /// <param name="navigator">The navigator whose region is searched.</param>
    /// <param name="segmentName">The name of the segment.</param>
    /// <returns>The segment.</returns>
    /// <exception cref="NestedSegmentMissingException">The region has no such nested segment.</exception>
    public static NameSegment FindNestedSegmentToNavigate([NotNull] this Navigator navigator, string segmentName)
    {
        IEnumerable<NameSegment> OfExactType(ImmutableArray<NameSegment> segments) => segments.Where(s => s.GetType() == typeof(NameSegment));
        var nestedSegment = FindNestedSegmentToNavigateCore(navigator, OfExactType, segmentName);
        if (nestedSegment is not null) return nestedSegment;
        else throw new NestedSegmentMissingException(segmentName, navigator.Region.Segment.Name);
    }

    /// <summary>
    /// Finds the dialog segment among the nested segments of the region of the navigator or of its parents.
    /// </summary>
    /// <param name="navigator">The navigator whose region is searched first.</param>
    /// <param name="segmentName">The name of the dialog segment.</param>
    /// <returns>The segment.</returns>
    /// <exception cref="NestedSegmentMissingException">No region has such a dialog segment.</exception>
    public static DialogSegment FindDialogSegmentToNavigate([NotNull] this Navigator navigator, string segmentName)
    {
        Navigator targetNavigator = navigator.ChildNavigator ?? navigator;
        for (Navigator? current = targetNavigator; current is not null; current = current.Parent)
        {
            var dialogSegment = FindNestedSegmentToNavigateCore(current, s => s.OfType<DialogSegment>(), segmentName);
            if (dialogSegment is not null) return dialogSegment;
        }

        throw new NestedSegmentMissingException(segmentName, targetNavigator.Region.Segment.Name);
    }

    /// <summary>
    /// Navigates to the default nested segment of the segment, and on to the defaults below it.
    /// </summary>
    /// <param name="navigator">The navigator that navigates the first segment.</param>
    /// <param name="initiator">The object that starts the navigation.</param>
    /// <param name="segment">The segment whose default nested segment is navigated.</param>
    /// <returns>The response of the navigation.</returns>
    /// <exception cref="ArgumentException">
    /// The default segment, or a default segment below it, needs data. It is an <see cref="ArgumentNullException"/> when
    /// the default segment itself does.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The segment, or a default segment below it, has more than one default segment, or a dialog has no view, or no
    /// navigator is registered for its view.
    /// </exception>
    public static ValueTask<NavigationResponse> NavigateDefaultAsync([NotNull] this Navigator navigator, object initiator, RouteSegment segment)
     => navigator.NavigateDefaultAsync(initiator, segment, HistoryMode.Push);

    /// <summary>
    /// Navigates to the default nested segment of the segment, and on to the defaults below it.
    /// </summary>
    /// <param name="navigator">The navigator that navigates the first segment.</param>
    /// <param name="initiator">The object that starts the navigation.</param>
    /// <param name="segment">The segment whose default nested segment is navigated.</param>
    /// <param name="historyMode">How the route is recorded in the history.</param>
    /// <returns>The response of the navigation.</returns>
    internal static async ValueTask<NavigationResponse> NavigateDefaultAsync(this Navigator navigator, object initiator, RouteSegment segment, HistoryMode historyMode)
    {
        var defaultSegment = segment.Nested.SingleOrDefault(x => x.IsDefault);
        if (defaultSegment is not null)
        {
            var route = defaultSegment.BuildDefaultRoute(navigator.ServiceProvider);
            return await navigator.NavigateRouteAsync(initiator, route, historyMode);
        }
        else
        {
            return new NoDefaultSegmentNavigationResponse(navigator.Route, navigator);
        }
    }

    /// <summary>
    /// Navigates to a nested segment of the region inside the content of the navigator.
    /// </summary>
    /// <param name="navigator">The navigator whose child region is used.</param>
    /// <param name="initiator">The object that starts the navigation.</param>
    /// <param name="segmentName">The name of the segment.</param>
    /// <param name="data">The data of the segment.</param>
    /// <returns>The response of the navigation.</returns>
    /// <exception cref="NestedSegmentMissingException">The region inside has no nested segment of the name.</exception>
    /// <exception cref="ArgumentException">
    /// The segment, or a default segment below it, needs data that <paramref name="data"/> does not give. It is an
    /// <see cref="ArgumentNullException"/> when the segment itself needs data and <paramref name="data"/> is
    /// <see langword="null"/>.
    /// </exception>
    /// <exception cref="NotSupportedException">A data map does not support the data.</exception>
    /// <exception cref="InvalidOperationException">
    /// The content of the navigator has no region inside it, a data segment has no data map and its value is not text, or a
    /// segment has more than one default segment.
    /// </exception>
    public static ValueTask<NavigationResponse> NavigateNestedSegmentAsync([NotNull] this Navigator navigator, object initiator, string segmentName, object? data = null)
    {
        var childNavigator = navigator.RequireChildNavigator();
        var nestedSegment = childNavigator.FindNestedSegmentToNavigate(segmentName);
        var route = nestedSegment.BuildDefaultRoute(navigator.ServiceProvider, data);
        return childNavigator.NavigateRouteAsync(initiator, route);
    }

    /// <summary>
    /// Navigates to a nested segment of the region of the navigator.
    /// </summary>
    /// <param name="navigator">The navigator whose region is used.</param>
    /// <param name="initiator">The object that starts the navigation.</param>
    /// <param name="segmentName">The name of the segment.</param>
    /// <param name="data">The data of the segment.</param>
    /// <returns>The response of the navigation.</returns>
    /// <exception cref="NestedSegmentMissingException">The region has no nested segment of the name.</exception>
    /// <exception cref="ArgumentException">
    /// The segment, or a default segment below it, needs data that <paramref name="data"/> does not give. It is an
    /// <see cref="ArgumentNullException"/> when the segment itself needs data and <paramref name="data"/> is
    /// <see langword="null"/>.
    /// </exception>
    /// <exception cref="NotSupportedException">A data map does not support the data.</exception>
    /// <exception cref="InvalidOperationException">
    /// A data segment has no data map and its value is not text, or a segment has more than one default segment.
    /// </exception>
    public static ValueTask<NavigationResponse> NavigateLocalSegmentAsync([NotNull] this Navigator navigator, object initiator, string segmentName, object? data = null)
    {
        var nestedSegment = navigator.FindNestedSegmentToNavigate(segmentName);
        return navigator.NavigateLocalSegmentAsync(initiator, nestedSegment, data);
    }

    /// <summary>
    /// Navigates to a nested segment of the region of the navigator.
    /// </summary>
    /// <param name="navigator">The navigator whose region is used.</param>
    /// <param name="initiator">The object that starts the navigation.</param>
    /// <param name="segment">The segment.</param>
    /// <param name="data">The data of the segment.</param>
    /// <returns>The response of the navigation.</returns>
    /// <exception cref="ArgumentException">
    /// The segment, or a default segment below it, needs data that <paramref name="data"/> does not give. It is an
    /// <see cref="ArgumentNullException"/> when the segment itself needs data and <paramref name="data"/> is
    /// <see langword="null"/>.
    /// </exception>
    /// <exception cref="NotSupportedException">A data map does not support the data.</exception>
    /// <exception cref="InvalidOperationException">
    /// A data segment has no data map and its value is not text, a segment has more than one default segment, or the
    /// segment is a dialog that has no view, or for whose view no navigator is registered.
    /// </exception>
    public static ValueTask<NavigationResponse> NavigateLocalSegmentAsync([NotNull] this Navigator navigator, object initiator, NameSegment segment, object? data = null)
    {
        var route = segment.BuildDefaultRoute(navigator.ServiceProvider, data);
        return navigator.NavigateRouteAsync(initiator, route);
    }

    /// <summary>
    /// Navigates to the segment of the item that the user selected, and to the default pages below it when the region
    /// inside the item shows no page.
    /// </summary>
    /// <remarks>
    /// The item is navigated alone first: an item that was selected before can still have its region with the pages
    /// that the user left there, and these stay. The page of an item may attach its region only when it is laid out,
    /// after the item was selected, so the default pages wait for it as long as <see cref="NavigationOptions.RegionTimeout"/>.
    /// A page that has attached no region by then fails the selection, and a selection whose page a newer navigation
    /// replaces meanwhile, also while the page of the item is still shown, is given up with a
    /// <see cref="NavigationSupersededResponse"/> that names the route of the selection, as a route that goes on below
    /// the page is.
    /// </remarks>
    /// <param name="selector">The navigator of the selector.</param>
    /// <param name="initiator">The object that starts the navigation.</param>
    /// <param name="segment">The segment of the item.</param>
    /// <returns>The response of the navigation, which is one for the item and the pages below it.</returns>
    internal static ValueTask<NavigationResponse> NavigateSelectedAsync(this Navigator selector, object initiator, NameSegment segment)
    {
        const HistoryMode historyMode = HistoryMode.Push;
        const NavigationMode mode = NavigationMode.New;
        var item = Routing.Route.Empty.Add(segment);
        // The page of the item from the root, taken now: a newer navigation can replace the page, or the pages around the
        // selector, while the item is shown and while its region is waited for
        var shown = RequestedRouteFromRoot(selector, item);
        // A selection that is made in a page that is hidden or covered by a dialog goes on there, as a route does
        var isStartedOnScreen = selector.IsOnScreen;
        // The selection goes on from the page around the selector, and the default pages from the page of the item
        var reached = new ReachedPage(selector.Parent);
        return selector.RunAsNavigationAsync(historyMode, mode, async navigation =>
        {
            var response = await NavigateSegmentsAsync(navigation, selector, initiator, item, historyMode, mode, reached, isStartedOnScreen, isSelection: true);
            if (!response.Success || DefaultPagesBelow(segment, selector) is not { } defaultPages) return response;

            // The page of the item, as the region numbered it when the item was selected, or as it was when the item was
            // selected already
            var shownPage = reached.ShownPage;
            if (await selector.WaitForChildNavigatorAsync(shown, shownPage, isStartedOnScreen, navigation.Superseded) is not { } content)
            {
                // The selection ends as a route to the item and its default pages would, not with the response of the
                // item alone
                var requested = shown.Join(defaultPages);
                return IsRegionWaitGivenUp(selector, shown, shownPage, isStartedOnScreen, navigation)
                    ? new NavigationSupersededResponse(requested, selector) { Mode = mode }
                    : new NavigationFailedResponse(selector.ActualRoute, selector)
                    {
                        Mode = mode,
                        Errors = [NoRegionError(shown, defaultPages.Segments[0])],
                        RequestedRoute = requested,
                        Retry = () => selector.RootNavigator.NavigateToAsync(initiator, requested, historyMode, NavigationMode.Refresh)
                    };
            }

            // The region of an item that was selected before keeps the pages that the user left there. A region that the
            // page attached only now was not there when the response of the item was made, so the route is read again
            if (selector.Route.IsPrefixOf(content.Route) && content.Route.Segments.Length > selector.Route.Segments.Length)
                return response with { Route = selector.ActualRoute };

            return await NavigateSegmentsAsync(navigation, content, initiator, defaultPages, historyMode, mode, reached, isStartedOnScreen, isSelection: true);
        }, announced: item);
    }

    /// <summary>
    /// Gets the route of the default pages below the segment, relative to its region, or <see langword="null"/> if it
    /// has none or one of them needs data that the route of the navigator does not have.
    /// </summary>
    private static Routing.Route? DefaultPagesBelow(NameSegment segment, Navigator navigator)
    {
        // The pages below a value are not shown without it. An item is selected without one, and is shown for the value
        // that its page had last
        RouteSegment page = navigator.Route.Segments is [.., DataSegmentInstance value] && ReferenceEquals(value.DataSegment, segment.DataSegment)
            ? value.DataSegment
            : segment;
        if (page is NameSegment { HasData: true }) return null;

        var steps = new List<RouteSegmentInstance>();
        var (data, missing) = NameSegment.AppendDefaultSegments(
            page, parent => parent.Nested.FirstOrDefault(s => s.IsDefault), navigator.ServiceProvider, steps, navigator.Route.Data
        );
        return missing is not null || steps.Count == 0 ? null : new Routing.Route(steps.ToImmutableArray(), data) { Given = NavigationData.Empty };
    }

    /// <summary>
    /// Navigates to a dialog.
    /// </summary>
    /// <param name="navigator">The navigator that the dialog is requested through.</param>
    /// <param name="initiator">The object that starts the navigation.</param>
    /// <param name="segmentName">The name of the dialog segment.</param>
    /// <param name="data">The data of the dialog.</param>
    /// <returns>The response of the navigation.</returns>
    /// <exception cref="NestedSegmentMissingException">No region has a dialog of the name.</exception>
    /// <exception cref="ArgumentException">
    /// The dialog, or a default segment below it, needs data that <paramref name="data"/> does not give. It is an
    /// <see cref="ArgumentNullException"/> when the dialog itself needs data and <paramref name="data"/> is
    /// <see langword="null"/>.
    /// </exception>
    /// <exception cref="NotSupportedException">A data map does not support the data.</exception>
    /// <exception cref="InvalidOperationException">
    /// A data segment has no data map and its value is not text, a segment has more than one default segment, or the
    /// dialog has no view, or no navigator is registered for its view.
    /// </exception>
    public static ValueTask<NavigationResponse> NavigateDialogSegmentAsync([NotNull] this Navigator navigator, object initiator, string segmentName, object? data = default)
    {
        var dialogSegment = navigator.FindDialogSegmentToNavigate(segmentName);
        var route = dialogSegment.BuildDefaultRoute(navigator.ServiceProvider, data);
        return navigator.NavigateRouteAsync(initiator, route);
    }
}
