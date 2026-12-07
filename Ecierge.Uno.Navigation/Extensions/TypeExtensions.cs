namespace Ecierge.Uno.Navigation;

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;

/// <summary>
/// Attribute to specify navigation parameter name which should be bound to the parameter.
/// </summary>
[AttributeUsage(AttributeTargets.Parameter, AllowMultiple = true)]
public class NavigationParameterAttribute : Attribute
{
    /// <summary>
    /// The name of the navigation parameter to bind to the parameter this attribute is applied to.
    /// </summary>
    public string ParameterName { get; }
    /// <summary>
    /// Initializes a new instance of the <see cref="NavigationParameterAttribute"/> class with the specified parameter name.
    /// </summary>
    /// <param name="parameterName">The name of the navigation parameter to bind to the parameter this attribute is applied to.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="parameterName"/> is null.</exception>
    public NavigationParameterAttribute(string parameterName)
    {
        ParameterName = parameterName ?? throw new ArgumentNullException(nameof(parameterName));
    }
}

internal static class TypeExtensions
{
    private static readonly Type ServiceProviderType = typeof(IServiceProvider);
    private static readonly Type WindowType = typeof(Window);
    private static readonly Type DispatcherType = typeof(DispatcherQueue);
    private static readonly Type NavigationScopeType = typeof(NavigationScope);
    private static readonly Type NameSegmentType = typeof(NameSegment);
    private static readonly Type NavigatorType = typeof(Navigator);

    /// <summary>
    /// Creates an instance of the specified service type using the provided service provider.
    /// </summary>
    /// <typeparam name="TService">The type of the service to create.</typeparam>
    /// <exception cref="InvalidOperationException">
    /// Thrown if the service provider does not implement <see cref="IKeyedServiceProvider"/> or if no suitable constructor is found.
    /// </exception>
    public static TService CreateWithNavigationParameters<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TService>([NotNull] IServiceProvider serviceProvider)
        where TService : class
    {
        var ksp = serviceProvider as IKeyedServiceProvider ?? throw new InvalidOperationException("Service provider must implement IKeyedServiceProvider to create instances with navigation parameters.");
        var type = typeof(TService);
        var constructorInfo = GetNavigationConstructor(type, ksp);
        if (constructorInfo is null)
            throw new InvalidOperationException($"No suitable constructor found for type '{type.FullName}' with navigation parameters.");
        var (constructor, parameters) = constructorInfo.Value;
        return (TService)constructor.Invoke(parameters);
    }

    /// <summary>
    /// Creates a factory function that can be used to create instances of the specified type with navigation parameters.
    /// </summary>
    /// <param name="type">The type to create an instance of.</param>
    /// <returns>A function that takes an <see cref="IServiceProvider"/> and returns an instance of the specified type.</returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown if the service provider does not implement <see cref="IKeyedServiceProvider"/> or if no suitable constructor is found.
    /// </exception>
    public static Func<IServiceProvider, object> GetFactoryWithNavigationParameters([NotNull, DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type) =>
        (sp) =>
        {
            var ksp = sp as IKeyedServiceProvider ?? throw new InvalidOperationException("Service provider must implement IKeyedServiceProvider to create instances with navigation parameters.");
            var constructorInfo = GetNavigationConstructor(type, ksp);
            if (constructorInfo is null)
                throw new InvalidOperationException($"No suitable constructor found for type '{type.FullName}' with navigation parameters.");
            var (constructor, parameters) = constructorInfo.Value;
            return constructor.Invoke(parameters);
        };

    [UnconditionalSuppressMessage("Trimming", "IL2072",
        Justification = "Activator.CreateInstance is only called after IsValueType check; value types always have a public parameterless constructor.")]
    public static (ConstructorInfo Constructor, object?[] Parameters)? GetNavigationConstructor(
        [NotNull, DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] this Type type,
        IKeyedServiceProvider services)
    {
        INavigationData navigationData = services.GetRequiredService<INavigationData>();

        var ctr = type.GetConstructors().FirstOrDefault();
        if (ctr is not null)
        {
            var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("Ecierge.Uno.Navigation");
            object? GetDefaultParameterValue(ParameterInfo parameter)
            {
                if (parameter.DefaultValue is not Missing)
                {
                    return parameter.DefaultValue;
                }
                logger.LogWarning("No data found for parameter '{parameterName}' of type '{type}'", parameter.Name, parameter.ParameterType);
                if (parameter.ParameterType.IsValueType)
                    return Activator.CreateInstance(parameter.ParameterType);
                else
                    return null;
            }

            var paras = ctr.GetParameters();
            var args = new List<object?>(paras.Length);
            var dataRegistry = services.GetRequiredService<INavigationDataRegistry>();
            foreach (var para in paras)
            {
                // 1. Try keyed services
                var serviceKey = para.GetCustomAttribute<FromKeyedServicesAttribute>()?.Key;
                if (serviceKey is not null && services.GetKeyedService(para.ParameterType, serviceKey) is { } keyedValue)
                {
                    args.Add(keyedValue);
                    continue;
                }
                // 2. Try general services
                else if (services.GetService(para.ParameterType) is { } value)
                {
                    args.Add(value);
                    continue;
                }

                var navigationParameterName =
                    para.CustomAttributes
                        .Where(attr => attr.AttributeType == typeof(NavigationParameterAttribute))
                        .Select(attr => attr.ConstructorArguments.First().Value?.ToString())
                        .Append(para.Name)
                        .Where(name => name is not null)
                        .Where(name => navigationData.ContainsKey(name!))
                        .FirstOrDefault();
                if (navigationParameterName is not null)
                {
                    // 3. Try get the handle of the entity, the entity or its task from the handle in navigation data
                    if (navigationData.TryGetValue(navigationParameterName, out var held)
                        && held is INavigationEntity handle
                        && TryGetHandleArgument(handle, para.ParameterType, out var handleArgument))
                    {
                        args.Add(handleArgument);
                        continue;
                    }

                    // 4. Try get entity from navigation data
                    if (dataRegistry.TryGetForAssignableEntity(para.ParameterType, out var dataMapType))
                    {
                        var map = (INavigationDataMap)services.GetRequiredService(dataMapType);
                        if (map.TryGetEntity(navigationData, navigationParameterName, out var value))
                        {
                            args.Add(value);
                            continue;
                        }
                    }
                    // 5. Try get entity task from navigation data
                    var parameterType = para.ParameterType;
                    if (parameterType.IsGenericType && parameterType.GetGenericTypeDefinition() == typeof(Task<>))
                    {
                        var entityType = parameterType.GetGenericArguments().First();
                        if (dataRegistry.TryGetForAssignableEntity(entityType, out dataMapType))
                        {
                            var map = (INavigationDataMap)services.GetRequiredService(dataMapType);
                            if (map.TryGetEntityTask(navigationData, navigationParameterName, out var task))
                            {
                                var dataItemTaskType = task!.GetType().GenericTypeArguments.First();
                                if (dataItemTaskType == entityType)
                                {
                                    args.Add(task);
                                    continue;
                                }
                                else if (dataItemTaskType.IsAssignableTo(entityType))
                                {
                                    var convertedTask = TaskConverter.Convert(task, entityType);
                                    args.Add(convertedTask);
                                    continue;
                                }
                            }
                        }
                    }
                    // TODO: Consider injecting primitives
                    // 6. Try string primitive
                    //if (para.ParameterType == typeof(string))
                    //{
                    //    if (navigationData.TryGetValue(navigationParameterName, out var value))
                    //    {
                    //        args.Add(value);
                    //        continue;
                    //    }
                    //}
                }
                // 7. Get default value if optional
                if (para.IsOptional)
                    args.Add(GetDefaultParameterValue(para));
                else
                {
                    logger.LogWarning("No service or navigation data item found for mandatory parameter '{parameterName}' of type '{type}'", para.Name, para.ParameterType);
                    return null;
                }
            }
            return (ctr, args.ToArray());
        }

        return null;
    }

    /// <summary>
    /// Gives a constructor parameter what it asks of the handle of an entity: the handle itself, the task of the entity
    /// (of a new attempt if the last one failed), or the entity if it is loaded.
    /// </summary>
    private static bool TryGetHandleArgument(INavigationEntity handle, Type parameterType, [NotNullWhen(true)] out object? argument)
    {
        if (parameterType.IsInstanceOfType(handle))
        {
            argument = handle;
            return true;
        }

        if (parameterType.IsGenericType && parameterType.GetGenericTypeDefinition() == typeof(Task<>))
        {
            var resultType = parameterType.GetGenericArguments()[0];
            if (resultType.IsAssignableFrom(handle.EntityType))
            {
                var task = handle.LoadAsync();
                argument = parameterType.IsInstanceOfType(task) ? task : TaskConverter.Convert(task, resultType);
                return true;
            }

            argument = null;
            return false;
        }

        if (parameterType.IsAssignableFrom(handle.EntityType) && handle.TryGetLoadedEntity(out var entity))
        {
            argument = entity;
            return true;
        }

        argument = null;
        return false;
    }

    internal class TaskConverter
    {
        static MethodInfo castMethod = typeof(TaskConverter).GetMethod(nameof(Cast), BindingFlags.NonPublic | BindingFlags.Static)!;

        [UnconditionalSuppressMessage("Trimming", "IL2060",
            Justification = "Cast<T> only performs a cast; it never accesses any members of T through reflection.")]
        public static object Convert(Task<object> task, Type targetType)
        {
            MethodInfo genericCastMethod = castMethod.MakeGenericMethod(targetType);
            return genericCastMethod.Invoke(null, new object[] { task })!;
        }

        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicParameterlessConstructor |
            DynamicallyAccessedMemberTypes.PublicMethods |
            DynamicallyAccessedMemberTypes.PublicProperties)]
        private static readonly Type TcsType = typeof(TaskCompletionSource<>);

        /// <summary>
        /// Converts a task to a task of another result type, which completes with the result of the original task.
        /// </summary>
        /// <returns>
        /// A task that completes with the result of the original task, fails or is canceled as the original task does,
        /// and fails with an <see cref="InvalidCastException"/> when the destination type cannot hold the result: the
        /// result is not an instance of it, or it is <see langword="null"/> and the type is a value type that is not
        /// nullable.
        /// </returns>
        /// <exception cref="ArgumentException"><paramref name="originalTask"/> is a task without a result.</exception>
        [UnconditionalSuppressMessage("Trimming", "IL2055",
            Justification = "TaskCompletionSource<T> imposes no DynamicallyAccessedMembers constraints on T; the closed generic type is always safe.")]
        [UnconditionalSuppressMessage("Trimming", "IL2077",
            Justification = "tcsType is the result of MakeGenericType on annotated TcsType field; parameterless constructor is preserved.")]
        [UnconditionalSuppressMessage("Trimming", "IL2080",
            Justification = "SetResult/SetException/SetCanceled/Task members of TaskCompletionSource<T> are preserved via DynamicallyAccessedMembers annotation on TcsType field.")]
        [UnconditionalSuppressMessage("Trimming", "IL2075",
            Justification = "originalTask is always a Task<T> at runtime; Task<T>.Result is a well-known property preserved by the runtime.")]
        public static Task Convert(Task originalTask, Type destinationType)
        {
            var originalTaskType = originalTask.GetType();
            var resultProperty = originalTaskType.GetProperty("Result");
            if (resultProperty == null)
                throw new ArgumentException("Provided task does not return value.");

            // Create TaskCompletionSource<U> dynamically
            var tcsType = TcsType.MakeGenericType(destinationType);
            var tcs = Activator.CreateInstance(tcsType);
            var setResultMethod = tcsType.GetMethod("SetResult")!;
            var setExceptionMethod = tcsType.GetMethod("SetException", new[] { typeof(IEnumerable<Exception>) })!;
            var trySetExceptionMethod = tcsType.GetMethod("TrySetException", new[] { typeof(IEnumerable<Exception>) })!;
            var setCanceledMethod = tcsType.GetMethod("SetCanceled", Type.EmptyTypes)!;
            var taskProperty = tcsType.GetProperty("Task")!;

            // The continuation runs at once for a task that is complete already, so the converted task is complete too when
            // it is returned. The constructor of a view model may read its result, and WebAssembly without multithreading,
            // which is the default, cannot wait for a continuation that is only queued
            var _ = originalTask.ContinueWith(t =>
            {
#pragma warning disable CA1031 // Do not catch general exception types
                try
                {
                    if (t.IsFaulted)
                    {
                        setExceptionMethod.Invoke(tcs, new object[] { t.Exception!.InnerExceptions });
                    }
                    else if (t.IsCanceled)
                    {
                        setCanceledMethod.Invoke(tcs, null);
                    }
                    else
                    {
                        var result = resultProperty.GetValue(t);
                        if (!CanHold(destinationType, result))
                            throw new InvalidCastException($"Cannot cast {result?.GetType().ToString() ?? "null"} to {destinationType}");

                        setResultMethod.Invoke(tcs, new[] { result });
                    }
                }
                catch (Exception ex)
                {
                    // Nobody else completes the converted task, so a failure here has to fail it, or whoever awaits it waits for ever
                    var error = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
                    trySetExceptionMethod.Invoke(tcs, new object[] { new[] { error } });
                }
#pragma warning restore CA1031 // Do not catch general exception types
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

            return (Task)taskProperty.GetValue(tcs)!;
        }


        // Null fits a reference type and a nullable value type; anything else must be an instance of the type
        private static bool CanHold(Type type, object? value)
         => value is null
            ? !type.IsValueType || Nullable.GetUnderlyingType(type) is not null
            : type.IsInstanceOfType(value);

        private static async Task<T> Cast<T>(Task<object> obj)
        {
            var result = await obj;
            return (T)result;
        }
    }

    internal static IEnumerable<Type> GetBaseTypes(this Type type)
    {
        var previousType = type;
        while (true)
        {
            var baseType = previousType.BaseType;
            if (baseType is null || baseType.FullName == previousType.FullName)
            {
                yield break;
            }
            else
            {
                yield return baseType;
                previousType = baseType;
            }
        }
    }
}
