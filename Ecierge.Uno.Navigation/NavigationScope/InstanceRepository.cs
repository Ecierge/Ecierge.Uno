namespace Ecierge.Uno;

using System;
using System.Collections.Generic;

/// <summary>
/// An instance that a route gave to a scope.
/// </summary>
/// <param name="Own">What the scope held before the routes, or <see langword="null"/> if it held nothing.</param>
/// <param name="Given">What the route gave, or <see langword="null"/> while its entity is not loaded.</param>
internal sealed record RouteInstance(object? Own, object? Given);

internal interface IInstanceRepository
{
    IDictionary<Type, object> Instances { get; }
}

public class InstanceRepository : IInstanceRepository, ISingletonInstanceRepository, IScopedInstanceRepository
{
    public IDictionary<Type, object> Instances { get; } = new Dictionary<Type, object>();

    /// <inheritdoc/>
    IDictionary<Type, RouteInstance> IScopedInstanceRepository.FromRoute { get; } = new Dictionary<Type, RouteInstance>();
}

internal interface IScopedInstanceRepository : IInstanceRepository
{
    /// <summary>
    /// Gets what the route of the scope gave to it, by the type. The next route takes it away.
    /// </summary>
    IDictionary<Type, RouteInstance> FromRoute { get; }
}

internal interface ISingletonInstanceRepository : IInstanceRepository { }

public class ScopedInstanceRepositoryOptions
{
    public HashSet<Type> TypesToClone { get; } = new HashSet<Type>();

    public ScopedInstanceRepositoryOptions AddTypeToClone(Type type)
    {
        TypesToClone.Add(type);
        return this;
    }

    public ScopedInstanceRepositoryOptions AddTypeToClone<T>() => AddTypeToClone(typeof(T));
}
