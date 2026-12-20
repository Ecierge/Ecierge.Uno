namespace Ecierge.Uno.Navigation;

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;

using Ecierge.Uno.Navigation.Routing;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

public interface INavigationData : IImmutableDictionary<string, object>
{
    TData? GetData<TData>()
        where TData : class;

    object? GetData(Type dataType);

    new INavigationData Add(string key, object value);
    INavigationData Add(KeyValuePair<string, object> kvp) => Add(kvp.Key, kvp.Value);
    new INavigationData Remove(string key);
    new INavigationData RemoveRange(IEnumerable<string> keys);
    new INavigationData Clear();
    new INavigationData SetItem(string key, object value);
    INavigationData Union(INavigationData? other);
}

public class NavigationData : INavigationData
{
    private readonly ImmutableDictionary<string, object> data;

    private NavigationData() => data = ImmutableDictionary.Create<string, object>(StringComparer.InvariantCultureIgnoreCase);
    protected NavigationData(ImmutableDictionary<string, object> data) => this.data = data;
    public static NavigationData Empty { get; } = new NavigationData();

    public NavigationData(IEnumerable<KeyValuePair<string, object>> data) => this.data = data.ToImmutableDictionary(StringComparer.InvariantCultureIgnoreCase);

    public object this[string key] => ((IReadOnlyDictionary<string, object>)data)[key];

    public IEnumerable<string> Keys => data.Keys;

    public IEnumerable<object> Values => data.Values;

    public int Count => data.Count;

    public bool IsEmpty => data.IsEmpty;

    public INavigationData Add(string key, object value) => new NavigationData(data.Add(key, value));
    public INavigationData Add(KeyValuePair<string, object> kvp) => Add(kvp.Key, kvp.Value);
    IImmutableDictionary<string, object> IImmutableDictionary<string, object>.Add(string key, object value) => Add(key, value);

    public INavigationData AddRange(IEnumerable<KeyValuePair<string, object>> pairs)
    {
        return new NavigationData((IImmutableDictionary<string, object>)data.AddRange(pairs));
    }
    IImmutableDictionary<string, object> IImmutableDictionary<string, object>.AddRange(IEnumerable<KeyValuePair<string, object>> pairs) => AddRange(pairs);

    public INavigationData Clear() => new NavigationData(data.Clear());
    IImmutableDictionary<string, object> IImmutableDictionary<string, object>.Clear() => Clear();

    public bool Contains(KeyValuePair<string, object> pair) => data.Contains(pair);

    public bool ContainsKey(string key) => data.ContainsKey(key);

    public TData? GetData<TData>()
        where TData : class
    {
        return TryGetValue(string.Empty, out var data) ? data as TData : default;
    }

    public object? GetData(Type dataType)
    {
        return TryGetValue(string.Empty, out var data) &&
            (data.GetType() == dataType || data.GetType().IsSubclassOf(dataType)) ? data : default;
    }

    public IEnumerator<KeyValuePair<string, object>> GetEnumerator() => data.GetEnumerator();

    public INavigationData Remove(string key) => new NavigationData(data.Remove(key));
    IImmutableDictionary<string, object> IImmutableDictionary<string, object>.Remove(string key) => Remove(key);

    public INavigationData RemoveRange(IEnumerable<string> keys) => new NavigationData(data.RemoveRange(keys));
    IImmutableDictionary<string, object> IImmutableDictionary<string, object>.RemoveRange(IEnumerable<string> keys) => RemoveRange(keys);

    public INavigationData SetItem(string key, object value) => new NavigationData(data.SetItem(key, value));
    IImmutableDictionary<string, object> IImmutableDictionary<string, object>.SetItem(string key, object value) => SetItem(key, value);

    public INavigationData SetItems(IEnumerable<KeyValuePair<string, object>> items) => new NavigationData(data.SetItems(items));
    IImmutableDictionary<string, object> IImmutableDictionary<string, object>.SetItems(IEnumerable<KeyValuePair<string, object>> items) => SetItems(items);

    public bool TryGetKey(string equalKey, out string actualKey) => data.TryGetKey(equalKey, out actualKey);

    public bool TryGetValue(string key, [MaybeNullWhen(false)] out object value) => data.TryGetValue(key, out value);

    public INavigationData Union(INavigationData? other)
    {
        if (other is null) return this;

        // The names are compared as this data compares them, so a name in another case replaces the value
        return new NavigationData(data.SetItems(other));
    }

    IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable)data).GetEnumerator();
}

internal static class RouteExtensions
{
    private static readonly Type genericTaskType = typeof(Task<>);

    /// <summary>
    /// Compares the names of data as <see cref="NavigationData"/> does.
    /// </summary>
    private static readonly StringComparer nameComparer = StringComparer.InvariantCultureIgnoreCase;

    /// <summary>
    /// Applies scoped instance services from the route's navigation data to the service provider.
    /// </summary>
    /// <remarks>
    /// Only an entity that is already loaded is added. A pending or a failed load is never waited for, because a
    /// wait on the thread of the user interface may never end, and a failed load has no entity. The instances of the
    /// types of the entities of the route that the scope held before are removed first, so that a page never gets
    /// the entity of an earlier route while its own one is loading. What an earlier route gave is taken away also when
    /// the route has no entity of the type, and the scope gets back what it held before the routes.
    /// </remarks>
    /// <param name="route">The route to apply scoped instance services from its navigation data.</param>
    /// <param name="serviceProvider">The services of the scope to add the instances to.</param>
    /// <returns>
    /// Puts back what the scope held before, for a navigation that did not happen: the pages that stay keep their
    /// entities.
    /// </returns>
    public static Action ApplyScopedInstanceServices(this Routing.Route route, IServiceProvider serviceProvider)
    {
        var scopedInstanceOptions = serviceProvider.GetService<IOptions<ScopedInstanceRepositoryOptions>>()?.Value;
        if (scopedInstanceOptions is null)
            return static () => { };

        var repository = serviceProvider.GetRequiredService<IScopedInstanceRepository>();
        var instances = repository.Instances;
        var fromRoute = repository.FromRoute;
        var before = new Dictionary<Type, object?>();
        object? Held(Type type) => instances.TryGetValue(type, out var held) ? held : null;
        void Put(Type type, object? instance)
        {
            if (instance is null) instances.Remove(type);
            else instances[type] = instance;
        }

        void Give(Type type, object? instance)
        {
            before.TryAdd(type, Held(type));
            var own = fromRoute.TryGetValue(type, out var given) ? given.Own : Held(type);
            fromRoute[type] = new RouteInstance(own, instance);
            Put(type, instance);
        }

        var fromRouteBefore = fromRoute.ToList();
        foreach (var (type, (own, given)) in fromRouteBefore)
        {
            var held = Held(type);
            before.Add(type, held);
            // What the application has set since stays
            if (ReferenceEquals(held, given)) Put(type, own);
        }

        fromRoute.Clear();

        var typesToClone = scopedInstanceOptions.TypesToClone;
        foreach (var value in route.Data.Values)
        {
            var entityType = value switch
            {
                INavigationEntity handle => handle.EntityType,
                Task task => GetTaskResultType(task),
                _ => null
            };
            if (entityType is not null && typesToClone.Contains(entityType)) Give(entityType, null);
        }

        foreach (var value in route.Data.Values)
        {
            switch (value)
            {
                case INavigationEntity handle:
                    if (typesToClone.Contains(handle.EntityType) && handle.TryGetLoadedEntity(out var entity))
                        Give(handle.EntityType, entity);
                    break;
                case Task task:
                    if (task.IsCompletedSuccessfully
                        && TryGetTaskResult(task, out var resultType, out var result)
                        && typesToClone.Contains(resultType))
                        Give(resultType, result);
                    break;
                default:
                    var serviceType = value.GetType();
                    if (typesToClone.Contains(serviceType)) Give(serviceType, value);
                    break;
            }
        }

        return () =>
        {
            foreach (var (type, held) in before) Put(type, held);
            fromRoute.Clear();
            foreach (var (type, given) in fromRouteBefore) fromRoute.Add(type, given);
        };
    }

    /// <summary>
    /// Makes sure that the data of the route holds the handle of the entity of every data segment of the route, shared
    /// with the data that already holds one for the same value, or the value as text when the segment has no data map.
    /// </summary>
    /// <remarks>
    /// A step that carries the task of its entity, as <see cref="Routing.Route.Add(DataSegment, string, Task, INavigationData)"/>
    /// gives it, gets a handle that loads the entity with that task, unless the data holds a handle for the value that fits
    /// the parents and the values of the route, or one that does not fit them and that was made with the task or started it.
    /// A task of another type is ignored.
    /// </remarks>
    /// <param name="route">The route.</param>
    /// <param name="serviceProvider">The services that give the data maps.</param>
    /// <param name="above">The steps of the routes above the route, which the data of the route holds the values of.</param>
    /// <returns>The route with the handles in its data.</returns>
    public static Routing.Route WithEntityHandles(this Routing.Route route, IServiceProvider serviceProvider, ImmutableArray<RouteSegmentInstance> above = default)
    {
        var data = route.Data;
        var steps = above.IsDefaultOrEmpty ? route.Segments : above.AddRange(route.Segments);
        var looks = new Looks();
        foreach (var step in route.Segments.OfType<DataSegmentInstance>())
        {
            if (step.DataSegment.DataMap is not { } mapType)
            {
                data = data.WithPlainValue(step.DataSegment, step.Primitive);
                continue;
            }

            var map = (INavigationDataMap)serviceProvider.GetRequiredService(mapType);
            var name = step.DataSegment.Name;
            // The data holds one value for a name that a page and a dialog can use for two. The handle of the other one
            // is among the ones that the route came with, or the history kept it with the step
            if (!HoldsHandleOf(data, name, map.EntityType, step.Primitive)
                && (HandleOf(route.Data, name, map.EntityType, step.Primitive) ?? step.KeptHandle) is { } known)
                data = data.SetItem(name, known);
            var held = HandleOf(data, name, map.EntityType, step.Primitive);
            var seen = data.SeenOnceBy(step.DataSegment, serviceProvider, steps, looks).WithoutHandleOfFewerValues(step.DataSegment);
            // A step that was taken from another route keeps the task that loaded its entity there. When the handle that was
            // made with that task or started it is under other parents here, the task goes with it. A task that the caller
            // supplies for the step is another one, and stays
            var entity = step.Data is { } task && GetTaskResultType(task) == map.EntityType && !HoldsHandleOf(seen, name, map.EntityType, step.Primitive)
                && !looks.LoadedUnderOtherParents(held, task)
                ? map.CreateEntity(task, step.Primitive, seen.Remove(name))
                : map.GetOrCreateEntity(seen, name, step.Primitive);
            data = data.SetItem(name, entity);
        }

        return ReferenceEquals(data, route.Data) ? route : route with { Data = data };
    }

    /// <summary>
    /// Adds the value of a data segment that has no data map, so that the pages find it in the data of the route as
    /// text. Something else that the caller gave under the name of the segment, such as an object or a task, stays.
    /// </summary>
    /// <param name="data">The data of the route.</param>
    /// <param name="segment">The data segment, which has no data map.</param>
    /// <param name="primitive">The value of the segment in the route.</param>
    /// <returns>The data with the value.</returns>
    internal static INavigationData WithPlainValue(this INavigationData data, DataSegment segment, string primitive)
     => data.TryGetValue(segment.Name, out var held) && (held is not string || held.Equals(primitive))
        ? data
        : data.SetItem(segment.Name, primitive);

    /// <summary>
    /// Gives the pages that are shown below other pages the values of the data segments that those pages have, so that
    /// all of them share one handle of an entity: a route that was read again has handles of its own.
    /// </summary>
    /// <param name="data">The data of the route that the pages belong to.</param>
    /// <param name="shown">The route of the pages that stay, which the route starts with.</param>
    /// <param name="rest">
    /// The steps of the pages that are shown below. A dialog among them can use the name of the data of a page for
    /// another value, and then it keeps its own.
    /// </param>
    /// <returns>The data with the values of the pages that stay.</returns>
    internal static INavigationData SharedWith(this INavigationData data, Routing.Route shown, ImmutableArray<RouteSegmentInstance> rest)
    {
        var values = rest.OfType<DataSegmentInstance>().ToList();
        foreach (var step in shown.Segments.OfType<DataSegmentInstance>())
        {
            var name = step.DataSegment.Name;
            var isTaken = values.Any(
                other => string.Equals(other.DataSegment.Name, name, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(other.Primitive, step.Primitive, StringComparison.OrdinalIgnoreCase)
            );
            if (!isTaken && shown.Data.TryGetValue(name, out var value)) data = data.SetItem(name, value);
        }

        return data;
    }

    /// <summary>
    /// Takes out the handles of the steps that would load their entities with other handles of the pages above than the
    /// data holds now, so that they are made again with those. A route that was read again has handles of its own, and the
    /// loader would wait for an entity that no page shows. A handle that has loaded its entity, or is loading it, stays: the
    /// history keeps the pages with the entities that they had.
    /// </summary>
    /// <param name="data">The data of the route, with the values of the pages that stay (see <see cref="SharedWith"/>).</param>
    /// <param name="steps">The steps of the pages that are shown below them.</param>
    /// <returns>The data, which holds the value of an entity instead of a handle that was taken out.</returns>
    internal static INavigationData WithoutHandlesUnderOthers(this INavigationData data, ImmutableArray<RouteSegmentInstance> steps)
    {
        foreach (var step in steps.OfType<DataSegmentInstance>())
        {
            if (data.TryGetValue(step.DataSegment.Name, out var value)
                && value is INavigationEntity handle and IRouteBoundEntity { Context: { } made } bound
                && bound.HasNothingLoaded()
                && made.Any(pair => pair.Value is INavigationEntity && data.TryGetValue(pair.Key, out var held) && held is INavigationEntity && !ReferenceEquals(held, pair.Value)))
                data = data.SetItem(step.DataSegment.Name, handle.Primitive);
        }

        return data;
    }

    /// <summary>
    /// Splits the data of a route at its dialog. A dialog can use the name of the data of a page for another value, as
    /// in <see cref="SharedWith"/>, so the pages before the dialog get the values of the pages under that name: the
    /// handles of their own steps, or the values of the pages above. The dialog gets its own value when it is opened.
    /// </summary>
    /// <param name="route">The route, whose data holds the handles of all its steps.</param>
    /// <param name="above">The data of the route of the pages above.</param>
    /// <param name="serviceProvider">The services that give the data maps.</param>
    /// <param name="stepsAbove">The steps of the route of the pages above.</param>
    /// <returns>
    /// The data of the pages before the dialog, and the values of the steps of the dialog and of the pages inside it;
    /// the data of the route and nothing when the route has no dialog.
    /// </returns>
    internal static (INavigationData Pages, INavigationData? Dialog) SplitAtDialog(
        this Routing.Route route,
        INavigationData above,
        IServiceProvider serviceProvider,
        ImmutableArray<RouteSegmentInstance> stepsAbove = default
    )
    {
        var pages = route.WithoutDialog();
        if (pages.Segments.Length == route.Segments.Length) return (route.Data, null);

        // The values of the steps of the dialog and of the pages inside it. Under these names the pages get what the
        // pages above hold, and a page of the route with such a name gets the handle of its own step
        var dialog = route.Data.RemoveRange(pages.Data.Keys);
        var data = route.Data.Union(new NavigationData(above.Where(pair => dialog.ContainsKey(pair.Key))));
        return ((pages with { Data = data }).WithEntityHandles(serviceProvider, stepsAbove).Data, dialog);
    }

    /// <summary>
    /// Keeps the handles of the page below a dialog with the steps of the route of the dialog, where its data holds
    /// another value under the name, so that going to the route again shows the page with the entities that it had.
    /// </summary>
    /// <param name="route">The route of the dialog.</param>
    /// <param name="page">The route of the page below the dialog, with the handles of the page.</param>
    /// <returns>The route with the handles of the page.</returns>
    internal static Routing.Route WithHandlesOfPage(this Routing.Route route, Routing.Route page)
    {
        var segments = route.Segments;
        for (var index = 0; index < page.Segments.Length; index++)
        {
            if (segments[index] is DataSegmentInstance step
                && page.Data.TryGetValue(step.DataSegment.Name, out var shown)
                && shown is INavigationEntity handle
                && string.Equals(handle.Primitive, step.Primitive, StringComparison.OrdinalIgnoreCase)
                && !HoldsHandleOf(route.Data, step.DataSegment.Name, handle.EntityType, step.Primitive))
                segments = segments.SetItem(index, step with { KeptHandle = handle });
        }

        return segments == route.Segments ? route : route with { Segments = segments };
    }

    /// <summary>
    /// Gives the dialog of a route, and the pages inside it, the data of the pages that the dialog is opened over: the
    /// innermost region, which can be below the navigator that the dialog is requested through. The handles of the steps
    /// from the dialog on are made again where they were made without these values, as their loaders need them.
    /// </summary>
    /// <param name="route">The route, whose data holds the handles of all its steps.</param>
    /// <param name="dialogStep">The index of the step of the dialog.</param>
    /// <param name="shown">The route of the pages that the dialog is opened over.</param>
    /// <param name="above">The data of the route of the pages above the navigator of the route.</param>
    /// <param name="dialog">The values of the steps of the dialog and of the pages inside it.</param>
    /// <param name="serviceProvider">The services that give the data maps.</param>
    /// <returns>The route with the data of the dialog.</returns>
    internal static Routing.Route OpenedOver(
        this Routing.Route route,
        int dialogStep,
        Routing.Route shown,
        INavigationData above,
        INavigationData? dialog,
        IServiceProvider serviceProvider
    )
    {
        // What the routes above hold can be older than what the pages that are shown hold, so these win over it. What
        // the route got besides it wins over both. What the caller gave wins over all of these, and is taken as it was
        // given: a retry goes through the pages again, which write their own values under the same names
        var own = route.Data.Where(pair => !above.TryGetValue(pair.Key, out var held) || !ReferenceEquals(held, pair.Value));
        var data = above.Union(shown.Data).Union(new NavigationData(own)).Union(route.Given).Union(dialog);
        var steps = new Routing.Route(route.Segments[dialogStep..], data);
        return route with { Data = steps.WithEntityHandles(serviceProvider, shown.Segments).Data };
    }

    /// <summary>
    /// Gives the route of a dialog that is open, or of a page inside it, over another page than the one that the dialog was
    /// opened over. The dialog has been created with the data of that page and keeps it, except for the names under which
    /// the new page has values of its own.
    /// </summary>
    /// <param name="route">The route from the root, which goes through the dialog.</param>
    /// <param name="page">The route from the root to the page that the dialog is over now.</param>
    /// <returns>The route of the page followed by the steps from the dialog on.</returns>
    internal static Routing.Route MovedOver(this Routing.Route route, Routing.Route page)
    {
        var steps = route.Segments[route.WithoutDialog().Segments.Length..];
        return new(page.Segments.AddRange(steps), page.Data.Union(route.Data).SharedWith(page, steps)) { Given = route.Given };
    }

    /// <summary>
    /// Gives the data of a route as the handle of a data segment may see it: without the values of the segments that
    /// are not above it, and without a handle of its own that was made under other parents or with other values that no
    /// segment is named after, because that handle loads the entity of those.
    /// </summary>
    /// <remarks>
    /// The handle keeps the data for as long as it lives. The handle of a page beside the segment would keep the page
    /// that was shown before it in the same way, and so on, so only the values above the segment stay, and the values
    /// that no segment is named after. The place of a dialog among the segments does not tell the page that it is
    /// opened over, so the values of all the pages that it may be opened over stay for it, except the values of the
    /// pages below a page that shows the entity of the dialog where the route has that page.
    /// </remarks>
    /// <param name="data">The data of the route.</param>
    /// <param name="segment">The data segment.</param>
    /// <param name="serviceProvider">The services that give the data maps.</param>
    /// <param name="steps">
    /// The steps of the route that the data belongs to, from the root, with the ones of the routes above. The route has
    /// a page when it has the step of the data of the page. Without the steps, the route has the pages whose parents
    /// the data holds the values of.
    /// </param>
    /// <returns>The data. The entities above the segment are in it as handles, as the loaders expect them.</returns>
    public static INavigationData AsSeenBy(this INavigationData data, DataSegment segment, IServiceProvider serviceProvider, IEnumerable<RouteSegmentInstance>? steps = null)
     => data.SeenOnceBy(segment, serviceProvider, steps, new Looks()).WithoutHandleOfFewerValues(segment);

    /// <summary>
    /// Does what <see cref="AsSeenBy"/> does, and only once for a segment and the same data. The handle of a parent is
    /// looked at for every handle below it, and again for the data that each of these was made with, so the number of
    /// looks would grow exponentially with the depth of the route.
    /// </summary>
    private static INavigationData SeenOnceBy(this INavigationData data, DataSegment segment, IServiceProvider serviceProvider, IEnumerable<RouteSegmentInstance>? steps, Looks looks)
    {
        if (!looks.TryGetValue((segment, data), out var seen))
            looks[(segment, data)] = seen = data.LookedAtBy(segment, serviceProvider, steps, looks);

        return seen;
    }

    private static INavigationData LookedAtBy(this INavigationData data, DataSegment segment, IServiceProvider serviceProvider, IEnumerable<RouteSegmentInstance>? steps, Looks looks)
    {
        if (data.Count == 0) return data;

        var parents = DataSegmentsAbove(segment).Reverse().ToList();
        var allPages = DataSegmentsOfPagesUnderDialog(segment).ToList();
        // A page that shows the entity of a dialog counts only where the route has the page
        var samePages = allPages
            .Where(page => nameComparer.Equals(page.Name, segment.Name) && HasPage(page, data, steps))
            .ToList();
        // The pages below a page that shows the entity of a dialog are not around the entity, as the ones below the
        // segment are not
        var notAround = DataSegmentsBelow(segment.Nested)
            .Concat(samePages.SelectMany(page => DataSegmentsBelow(page.Nested)))
            .Select(below => below.Name)
            .Append(segment.Name)
            .ToHashSet(nameComparer);
        var pages = OnePerName(allPages.Where(page => !notAround.Contains(page.Name)).ToList(), data, steps, serviceProvider);
        List<DataSegment> around = [.. parents, .. pages];
        var segmentNames = DataSegmentsBelow(RootOf(segment).Nested).Select(other => other.Name).ToHashSet(nameComparer);
        data = data
            .RemoveRange(segmentNames.Except(around.Select(other => other.Name).Append(segment.Name), nameComparer).ToList())
            .WithHandlesOf(around, serviceProvider, steps, looks);

        // A handle that was made without the data of a route loads by its value alone, so it fits anywhere
        if (!data.TryGetValue(segment.Name, out var value)
            || value is not INavigationEntity held
            || held is not IRouteBoundEntity { Context: { } made })
            return data;

        // A page that shows the entity of a dialog tells which pages are above the entity. A page below it, whose value
        // only the data holds, does not make the handle unfit
        var above = parents
            .Concat(samePages.Count > 0 ? samePages.SelectMany(DataSegmentsAbove) : pages)
            .Where(other => !nameComparer.Equals(other.Name, segment.Name));
        var normalized = made.WithHandlesOf(around, serviceProvider, steps, looks);
        var place = PlaceOf(normalized, data, above, around, segmentNames);
        // A parent that the handle holds as a task or an entity is the same parent as the handle that the data holds,
        // but the loader of the handle would not get the handle of the parent, which a loader expects. The handle is
        // made again, and keeps the entity that it has loaded.
        if (place == HandlePlace.Same && !ReferenceEquals(normalized, made)) place = HandlePlace.Unknown;
        if (place == HandlePlace.Same) return data;
        if (place == HandlePlace.Other) looks.UnderOtherParents.Add(held);

        // An entity that was given before its place was known is the entity of this place, so it is not requested again.
        // Its task goes to the data map, because the entity of a map can be text, which is read as a value
        return place == HandlePlace.Unknown && held.TryGetLoadedEntity(out _) && held.LoadTask is { IsCompletedSuccessfully: true } loaded
            ? data.SetItem(segment.Name, loaded)
            : data.SetItem(segment.Name, held.Primitive);
    }

    private static bool HasNothingLoaded(this IRouteBoundEntity handle)
     => handle.CurrentAttempt is null or { IsFaulted: true } or { IsCanceled: true };

    /// <summary>
    /// Takes the handle of a segment out of the data that the segment may see when the data has a value that no segment is
    /// named after and that the handle was made without: its loader may need it. A handle that has loaded its entity, or is
    /// loading it, did without the value and stays.
    /// </summary>
    /// <param name="seen">The data that the segment may see (see <see cref="AsSeenBy"/>).</param>
    /// <param name="segment">The data segment.</param>
    /// <returns>The data, which holds the value of the entity instead of a handle that was taken out.</returns>
    private static INavigationData WithoutHandleOfFewerValues(this INavigationData seen, DataSegment segment)
    {
        if (!seen.TryGetValue(segment.Name, out var value)
            || value is not (INavigationEntity handle and IRouteBoundEntity { Context: { } made } bound)
            || !bound.HasNothingLoaded()
            || seen.Keys.All(made.ContainsKey))
            return seen;

        var segmentNames = DataSegmentsBelow(RootOf(segment).Nested).Select(other => other.Name).ToHashSet(nameComparer);
        return seen.Keys.All(name => segmentNames.Contains(name) || made.ContainsKey(name)) ? seen : seen.SetItem(segment.Name, handle.Primitive);
    }

    /// <summary>
    /// Gives the data with the handles of the entities that it holds as something else: as the entity, as its value or
    /// as a task that succeeded. A pending task does not know the value of its entity, so it stays. A handle that was
    /// made under other values of the segments above it, or with other values that no segment is named after, is made
    /// again, as <see cref="AsSeenBy"/> does for the handle of its own segment, because it loads the entity of those
    /// values.
    /// </summary>
    /// <param name="data">The data of the route.</param>
    /// <param name="segments">The data segments of the entities, every one after the segments above it.</param>
    /// <param name="serviceProvider">The services that give the data maps.</param>
    /// <param name="steps">The steps of the route, as <see cref="AsSeenBy"/> takes them.</param>
    /// <param name="looks">What was looked at already.</param>
    /// <returns>The data.</returns>
    private static INavigationData WithHandlesOf(this INavigationData data, IReadOnlyList<DataSegment> segments, IServiceProvider serviceProvider, IEnumerable<RouteSegmentInstance>? steps, Looks looks)
    {
        foreach (var segment in segments)
        {
            if (segment.DataMap is not { } mapType || !data.TryGetValue(segment.Name, out var value))
                continue;

            var map = (INavigationDataMap)serviceProvider.GetRequiredService(mapType);
            var isHandle = value is INavigationEntity;
            if (!isHandle && value is not string && !map.TryGetEntity(data, segment.Name, out _))
                continue;

            var seen = data.SeenOnceBy(segment, serviceProvider, steps, looks);
            // A handle that comes back is the one that fits the values above it
            if (isHandle && seen.TryGetValue(segment.Name, out var kept) && ReferenceEquals(kept, value))
                continue;

            data = data.SetItem(segment.Name, map.GetEntity(seen, segment.Name));
        }

        return data;
    }

    /// <summary>
    /// What segments may see of the data that was looked at, by the segment and the data.
    /// </summary>
    private sealed class Looks() : Dictionary<(DataSegment Segment, INavigationData Data), INavigationData>(new SameLook())
    {
        /// <summary>
        /// The handles that a look found under other parents than the ones of the route, or with other values that no
        /// segment is named after.
        /// </summary>
        public HashSet<INavigationEntity> UnderOtherParents { get; } = [];

        /// <summary>Tells whether the task loaded the entity of other parents: the handle that it is an attempt of is under them.</summary>
        /// <param name="handle">The handle that the data holds for the value, if it holds one.</param>
        /// <param name="task">The task of a step.</param>
        public bool LoadedUnderOtherParents(INavigationEntity? handle, Task task)
         => handle is IRouteBoundEntity bound && bound.IsAttempt(task) && UnderOtherParents.Contains(handle);
    }

    /// <summary>
    /// Takes two looks for the same one when they are of one segment and of data that hold the very same values.
    /// </summary>
    private sealed class SameLook : IEqualityComparer<(DataSegment Segment, INavigationData Data)>
    {
        /// <inheritdoc/>
        public bool Equals((DataSegment Segment, INavigationData Data) first, (DataSegment Segment, INavigationData Data) second)
         => ReferenceEquals(first.Segment, second.Segment)
            && first.Data.Count == second.Data.Count
            && first.Data.All(pair => second.Data.TryGetValue(pair.Key, out var value) && ReferenceEquals(value, pair.Value));

        /// <inheritdoc/>
        public int GetHashCode((DataSegment Segment, INavigationData Data) look)
         => look.Data.Aggregate(RuntimeHelpers.GetHashCode(look.Segment), (hash, pair) => hash ^ RuntimeHelpers.GetHashCode(pair.Value));
    }

    /// <summary>
    /// Where a handle was made, compared with the data of a route.
    /// </summary>
    private enum HandlePlace
    {
        /// <summary>
        /// Under the parents that the data holds, so the handle loads the entity of the route.
        /// </summary>
        Same,

        /// <summary>
        /// Where a parent that the data holds was not known, or was not given as its handle, so the handle cannot load
        /// an entity that is found inside it.
        /// </summary>
        Unknown,

        /// <summary>
        /// Under other parents, or with another value that no segment is named after, so the handle may load another
        /// entity.
        /// </summary>
        Other
    }

    /// <summary>
    /// Compares the values that a handle was made with and the values that the data holds, together with the values
    /// that the handles of the parents on both sides were made with. A value that only one of them knows says nothing:
    /// the data of a nested route may leave it out. A value that no segment is named after is compared too, as the loader
    /// may read it.
    /// </summary>
    /// <param name="made">The data that the handle was made with.</param>
    /// <param name="data">The data of the route.</param>
    /// <param name="above">The data segments that the entity of the handle is found inside.</param>
    /// <param name="around">
    /// These segments and the ones of the other pages that a dialog may be opened over, whose values the loader may read,
    /// every one after the segments above it.
    /// </param>
    /// <param name="segmentNames">The names of all the data segments.</param>
    /// <returns>The place.</returns>
    private static HandlePlace PlaceOf(INavigationData made, INavigationData data, IEnumerable<DataSegment> above, IReadOnlyList<DataSegment> around, HashSet<string> segmentNames)
    {
        var madeInside = made.WithValuesAboveParents(around);
        var inside = data.WithValuesAboveParents(around);
        if (around.Any(segment => IsAnother(segment.Name))
            || made.Keys.Any(name => !segmentNames.Contains(name) && IsAnother(name)))
            return HandlePlace.Other;
        return above.Any(segment => data.ContainsKey(segment.Name) && !made.ContainsKey(segment.Name))
            ? HandlePlace.Unknown
            : HandlePlace.Same;

        bool IsAnother(string name)
         => madeInside.TryGetValue(name, out var before) && inside.TryGetValue(name, out var now) && !IsSameValue(before, now);
    }

    /// <summary>
    /// Adds the values above the parents that the data holds handles of, as these handles were made with them, where
    /// the data has none of its own. Two handles of one value can be inside different parents, and two of a dialog can
    /// be opened over different pages.
    /// </summary>
    /// <param name="data">The data of a route.</param>
    /// <param name="segments">The data segments of the parents, every one after the segments above it.</param>
    /// <returns>The data with these values.</returns>
    private static INavigationData WithValuesAboveParents(this INavigationData data, IReadOnlyList<DataSegment> segments)
    {
        // The nearest parent comes first, so what it was made inside wins over what a farther one was made inside
        foreach (var segment in segments.Reverse())
        {
            if (!data.TryGetValue(segment.Name, out var value) || value is not IRouteBoundEntity { Context: { } made })
                continue;

            // What a parent inside a dialog is opened over is around it too
            foreach (var above in DataSegmentsAbove(segment).Concat(DataSegmentsOfPagesUnderDialog(segment)))
            {
                if (!data.ContainsKey(above.Name) && made.TryGetValue(above.Name, out var captured))
                    data = data.Add(above.Name, captured);
            }
        }

        return data;
    }

    // One value can name entities of two types, where alternative pages use one name for their data
    private static bool IsSameValue(object before, object now)
     => Equals(before, now)
        || (ValueOf(before) is { } was
            && ValueOf(now) is { } becomes
            && string.Equals(was, becomes, StringComparison.OrdinalIgnoreCase)
            && !(before is INavigationEntity one && now is INavigationEntity other && one.EntityType != other.EntityType));

    private static string? ValueOf(object value) => value switch
    {
        INavigationEntity handle => handle.Primitive,
        string text => text,
        _ => null
    };

    /// <summary>
    /// Leaves one page of every name that the data of the pages has, in the order of the pages. Alternative pages can use
    /// one name, each for entities of a map of its own: the page whose map takes the entity that the data holds is left,
    /// else the page that the route has, else the first one.
    /// </summary>
    private static List<DataSegment> OnePerName(List<DataSegment> pages, INavigationData data, IEnumerable<RouteSegmentInstance>? steps, IServiceProvider serviceProvider)
    {
        var applicable = pages
            .GroupBy(page => page.Name, nameComparer)
            .Select(
                named => named
                    .OrderByDescending(page => HoldsEntityOf(page, data, serviceProvider))
                    .ThenByDescending(page => HasPage(page, data, steps))
                    .First()
            )
            .ToHashSet<DataSegment>(ReferenceEqualityComparer.Instance);
        return pages.FindAll(applicable.Contains);
    }

    /// <summary>
    /// Tells that the data holds, under the name of the page, an entity of the map of the page, a task of one or its
    /// handle. A text does not tell: it can be the value of the entity of any of the pages.
    /// </summary>
    private static bool HoldsEntityOf(DataSegment page, INavigationData data, IServiceProvider serviceProvider)
    {
        if (page.DataMap is not { } mapType || !data.TryGetValue(page.Name, out var value) || value is string) return false;

        var entityType = ((INavigationDataMap)serviceProvider.GetRequiredService(mapType)).EntityType;
        return value switch
        {
            INavigationEntity handle => handle.EntityType == entityType,
            Task task => GetTaskResultType(task) == entityType,
            _ => entityType.IsInstanceOfType(value)
        };
    }

    /// <summary>
    /// Tells that a route has a page: its steps hold the step of the data of the page. Where the steps are not known,
    /// the data tells: it holds the values of the segments above the page.
    /// </summary>
    private static bool HasPage(DataSegment page, INavigationData data, IEnumerable<RouteSegmentInstance>? steps)
     => steps is null
        ? DataSegmentsAbove(page).All(parent => data.ContainsKey(parent.Name))
        : steps.Any(step => step is DataSegmentInstance own && ReferenceEquals(own.DataSegment, page));

    private static RouteSegment RootOf(RouteSegment segment)
    {
        while (segment.ParentSegment is { } parent) segment = parent;
        return segment;
    }

    /// <summary>
    /// Tells whether a segment is declared below a data segment, so that its page or dialog is for the entity of that one.
    /// </summary>
    /// <param name="above">The data segment.</param>
    /// <param name="segment">The segment that can be below it.</param>
    /// <returns><see langword="true"/> if it is.</returns>
    internal static bool IsAbove(this DataSegment above, RouteSegment segment)
    {
        for (var parent = segment.ParentSegment; parent is not null; parent = parent.ParentSegment)
        {
            if (ReferenceEquals(parent, above)) return true;
        }

        return false;
    }

    private static IEnumerable<DataSegment> DataSegmentsAbove(DataSegment segment)
    {
        for (var parent = segment.ParentSegment; parent is not null; parent = parent.ParentSegment)
        {
            if (parent is DataSegment data) yield return data;
        }
    }

    /// <summary>
    /// Gives the data segments of the pages that the dialog around the segment may be opened over: the pages below the
    /// segment that offers the dialog. There are none for a segment that is not inside a dialog.
    /// </summary>
    private static IEnumerable<DataSegment> DataSegmentsOfPagesUnderDialog(DataSegment segment)
    {
        for (RouteSegment? current = segment; current is not null; current = current.ParentSegment)
        {
            if (current is DialogSegment { ParentSegment: { } owner }) return DataSegmentsBelow(owner.Nested, withDialogs: false);
        }

        return [];
    }

    private static IEnumerable<DataSegment> DataSegmentsBelow(ImmutableArray<NameSegment> segments, bool withDialogs = true)
    {
        foreach (var segment in segments)
        {
            if (!withDialogs && segment is DialogSegment) continue;

            if (segment.DataSegment is { } own)
            {
                yield return own;
                foreach (var below in DataSegmentsBelow(own.Nested, withDialogs)) yield return below;
            }

            foreach (var below in DataSegmentsBelow(segment.Nested, withDialogs)) yield return below;
        }
    }

    private static INavigationEntity? HandleOf(INavigationData data, string name, Type entityType, string primitive)
     => data.TryGetValue(name, out var value)
        && value is INavigationEntity entity
        && entity.EntityType == entityType
        && string.Equals(entity.Primitive, primitive, StringComparison.OrdinalIgnoreCase)
            ? entity
            : null;

    private static bool HoldsHandleOf(INavigationData data, string name, Type entityType, string primitive)
     => HandleOf(data, name, entityType, primitive) is not null;

    /// <summary>
    /// Finds the type of the result of a task. An async method returns a task of a private subclass of
    /// <see cref="Task{TResult}"/>, so the base types are searched.
    /// </summary>
    private static Type? GetTaskType(Task task)
    {
        for (var type = task.GetType(); type is not null; type = type.BaseType)
        {
            if (type.IsGenericType && type.GetGenericTypeDefinition() == genericTaskType) return type;
        }

        return null;
    }

    private static Type? GetTaskResultType(Task task) => GetTaskType(task)?.GetGenericArguments()[0];

    // Task<T>.Result is a well-known property that the trimmer preserves; the task is completed, so reading it does not wait.
    [UnconditionalSuppressMessage("Trimming", "IL2075",
        Justification = "Task<T>.Result is a well-known property that the trimmer preserves.")]
    private static bool TryGetTaskResult(Task task, [NotNullWhen(true)] out Type? resultType, [NotNullWhen(true)] out object? result)
    {
        var type = GetTaskType(task);
        resultType = type?.GetGenericArguments()[0];
        result = type?.GetProperty("Result")?.GetValue(task);
        return resultType is not null && result is not null;
    }
}
