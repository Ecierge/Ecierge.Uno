namespace Ecierge.Uno.Navigation;

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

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

        var dictionary = new Dictionary<string, object>(data);
        foreach (var pair in other)
        {
            dictionary[pair.Key] = pair.Value;
        }
        return new NavigationData(dictionary);
    }

    IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable)data).GetEnumerator();
}

internal static class RouteExtensions
{
    private static readonly Type genericTaskType = typeof(Task<>);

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
    /// gives it, gets a handle that loads the entity with that task, unless the data holds a handle for the value already.
    /// A task of another type is ignored.
    /// </remarks>
    /// <param name="route">The route.</param>
    /// <param name="serviceProvider">The services that give the data maps.</param>
    /// <returns>The route with the handles in its data.</returns>
    public static Routing.Route WithEntityHandles(this Routing.Route route, IServiceProvider serviceProvider)
    {
        var data = route.Data;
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
            if (!HoldsHandleOf(data, name, step.Primitive)
                && (HandleOf(route.Data, name, step.Primitive) ?? step.KeptHandle) is { } known)
                data = data.SetItem(name, known);
            var seen = data.AsSeenBy(step.DataSegment);
            var entity = step.Data is { } task && GetTaskResultType(task) == map.EntityType && !HoldsHandleOf(seen, name, step.Primitive)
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
    /// Splits the data of a route at its dialog. A dialog can use the name of the data of a page for another value, as
    /// in <see cref="SharedWith"/>, so the pages before the dialog get the values of the pages under that name: the
    /// handles of their own steps, or the values of the pages above. The dialog gets its own value when it is opened.
    /// </summary>
    /// <param name="route">The route, whose data holds the handles of all its steps.</param>
    /// <param name="above">The data of the route of the pages above.</param>
    /// <param name="serviceProvider">The services that give the data maps.</param>
    /// <returns>
    /// The data of the pages before the dialog, and the values of the steps of the dialog and of the pages inside it;
    /// the data of the route and nothing when the route has no dialog.
    /// </returns>
    internal static (INavigationData Pages, INavigationData? Dialog) SplitAtDialog(this Routing.Route route, INavigationData above, IServiceProvider serviceProvider)
    {
        var pages = route.WithoutDialog();
        if (pages.Segments.Length == route.Segments.Length) return (route.Data, null);

        // The values of the steps of the dialog and of the pages inside it. Under these names the pages get what the
        // pages above hold, and a page of the route with such a name gets the handle of its own step
        var dialog = route.Data.RemoveRange(pages.Data.Keys);
        var data = route.Data.Union(new NavigationData(above.Where(pair => dialog.ContainsKey(pair.Key))));
        return ((pages with { Data = data }).WithEntityHandles(serviceProvider).Data, dialog);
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
                && !HoldsHandleOf(route.Data, step.DataSegment.Name, step.Primitive)
                && HandleOf(page.Data, step.DataSegment.Name, step.Primitive) is { } handle)
                segments = segments.SetItem(index, step with { KeptHandle = handle });
        }

        return segments == route.Segments ? route : route with { Segments = segments };
    }

    /// <summary>
    /// Gives the data of a route as the handle of a data segment may see it: without the values of the segments below,
    /// which belong to the value that is being given, and with the value alone in place of a handle that was made
    /// under other parents, because that handle loads the entity of those parents.
    /// </summary>
    /// <param name="data">The data of the route.</param>
    /// <param name="segment">The data segment.</param>
    /// <returns>The data.</returns>
    public static INavigationData AsSeenBy(this INavigationData data, DataSegment segment)
    {
        var parents = DataSegmentsAbove(segment).ToList();
        // A name that is used again below does not take the value of a parent with it
        data = data.RemoveRange(DataNamesBelow(segment.Nested)
            .Except(parents.Select(parent => parent.Name).Append(segment.Name), StringComparer.InvariantCultureIgnoreCase)
            .ToList());

        return data.TryGetValue(segment.Name, out var value) && value is INavigationEntity held && !IsMadeUnder(held, data, parents)
            ? data.SetItem(segment.Name, held.Primitive)
            : data;
    }

    /// <summary>
    /// A handle that was made without the data of a route loads by its value alone, so it fits anywhere.
    /// </summary>
    private static bool IsMadeUnder(INavigationEntity handle, INavigationData data, IEnumerable<DataSegment> parents)
     => handle is not IRouteBoundEntity { Context: { } made }
        || parents.All(parent =>
            !made.TryGetValue(parent.Name, out var before)
            || !data.TryGetValue(parent.Name, out var now)
            || ValueOf(before) is not { } was
            || ValueOf(now) is not { } becomes
            || string.Equals(was, becomes, StringComparison.OrdinalIgnoreCase));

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

    private static IEnumerable<string> DataNamesBelow(ImmutableArray<NameSegment> segments)
    {
        foreach (var segment in segments)
        {
            if (segment.DataSegment is { } own)
            {
                yield return own.Name;
                foreach (var name in DataNamesBelow(own.Nested)) yield return name;
            }

            foreach (var name in DataNamesBelow(segment.Nested)) yield return name;
        }
    }

    private static INavigationEntity? HandleOf(INavigationData data, string name, string primitive)
     => data.TryGetValue(name, out var value)
        && value is INavigationEntity entity
        && string.Equals(entity.Primitive, primitive, StringComparison.OrdinalIgnoreCase)
            ? entity
            : null;

    private static bool HoldsHandleOf(INavigationData data, string name, string primitive)
     => HandleOf(data, name, primitive) is not null;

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
