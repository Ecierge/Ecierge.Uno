namespace Ecierge.Uno.Navigation;

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

/// <summary>
/// The result of one navigator navigating to one segment.
/// </summary>
public readonly record struct NavigationResult
{
    private readonly IReadOnlyList<string>? errors;

    /// <summary>
    /// Gets the segment that the navigator navigated to, or <see langword="null"/> if the navigation failed.
    /// </summary>
    public RouteSegment? SegmentNavigated { get; }

    /// <summary>
    /// Gets the object that the navigation produced, for example the new view.
    /// </summary>
    public object? Result { get; }

    /// <summary>
    /// Gets a value that tells that the route already corresponds to the current route, so no navigation was necessary.
    /// </summary>
    public bool IsSkipped { get; }

    /// <summary>
    /// Gets a value that tells that the navigation rules refused the route.
    /// </summary>
    public bool IsDenied { get; private init; }

    /// <summary>
    /// Gets a value that tells that the navigation did not fail but was given up: the user went back or forward, or the
    /// region shows the page of another navigation or was emptied.
    /// </summary>
    internal bool IsReplaced { get; init; }

    /// <summary>
    /// Gets the number of the page that the region recorded as shown (see <see cref="Navigator.ShownPage"/>), which is
    /// the page that it already showed when the navigation was skipped, or <see langword="null"/> if it recorded none:
    /// the navigation failed, or it was given up while its page was created and the region shows something newer.
    /// </summary>
    internal long? ShownPage { get; init; }

    /// <summary>
    /// Gets what is cancelled when the page of <see cref="ShownPage"/> is taken out of the region. A view that is taken out
    /// before it is loaded never loads.
    /// </summary>
    internal CancellationToken PageRemoved { get; init; }

    /// <summary>
    /// Gets the reasons why the navigation failed, or an empty list if it did not.
    /// </summary>
    public IReadOnlyList<string> Errors => errors ?? [];

    /// <summary>
    /// Gets a value that tells that the navigator navigated to the segment.
    /// </summary>
    // Lets a caller that has checked this property use the segment and the request without a null check: the compiler
    // takes them as not null there
    [MemberNotNullWhen(true, nameof(SegmentNavigated), nameof(Request))]
    public bool Success => SegmentNavigated is not null;

    /// <summary>
    /// Gets the request that was navigated, with the data that the navigation added to it, or
    /// <see langword="null"/> if the navigation failed.
    /// </summary>
    public NavigationRequest? Request { get; init; }

    /// <summary>
    /// Creates the result of a successful navigation.
    /// </summary>
    /// <param name="request">The request that was navigated.</param>
    /// <param name="result">The object that the navigation produced.</param>
    /// <param name="isSkipped">Whether the route was already current.</param>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is <see langword="null"/>.</exception>
    public NavigationResult(NavigationRequest request, object? result = null, bool isSkipped = false)
    {
        Request = request ?? throw new ArgumentNullException(nameof(request));
        SegmentNavigated = request.RouteSegment;
        Result = result;
        IsSkipped = isSkipped;
    }

    /// <summary>
    /// Creates the result of a failed navigation.
    /// </summary>
    /// <param name="errors">The reasons of the failure.</param>
    /// <exception cref="ArgumentNullException"><paramref name="errors"/> is <see langword="null"/>.</exception>
    public NavigationResult(params IReadOnlyList<string> errors) => this.errors = errors ?? throw new ArgumentNullException(nameof(errors));

    /// <summary>
    /// Creates the result of a navigation that the navigation rules refused.
    /// </summary>
    /// <param name="reasons">The reasons that the rules gave.</param>
    /// <returns>The failed result.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="reasons"/> is <see langword="null"/>.</exception>
    public static NavigationResult Denied(IReadOnlyList<string> reasons)
     => new(reasons) { IsDenied = true };
}

/// <summary>
/// The result of one navigator navigating to one segment, with a typed result object.
/// </summary>
/// <typeparam name="T">The type of the object that the navigation produced.</typeparam>
public readonly record struct NavigationResult<T>
{
    private readonly IReadOnlyList<string>? errors;

    /// <summary>
    /// Gets the segment that the navigator navigated to, or <see langword="null"/> if the navigation failed.
    /// </summary>
    public RouteSegment? SegmentNavigated { get; }

    /// <summary>
    /// Gets the object that the navigation produced.
    /// </summary>
    public T? Result { get; }

    /// <summary>
    /// Gets the reasons why the navigation failed, or an empty list if it did not.
    /// </summary>
    public IReadOnlyList<string> Errors => errors ?? [];

    /// <summary>
    /// Gets a value that tells that the navigator navigated to the segment.
    /// </summary>
    // Lets a caller that has checked this property use the segment and the request without a null check: the compiler
    // takes them as not null there
    [MemberNotNullWhen(true, nameof(SegmentNavigated), nameof(Request))]
    public bool Success => SegmentNavigated is not null;

    /// <summary>
    /// Gets the request that was navigated, or <see langword="null"/> if the navigation failed.
    /// </summary>
    public NavigationRequest? Request { get; init; }

    /// <summary>
    /// Creates the result of a successful navigation.
    /// </summary>
    /// <param name="request">The request that was navigated.</param>
    /// <param name="result">The object that the navigation produced.</param>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is <see langword="null"/>.</exception>
    public NavigationResult(NavigationRequest request, T? result = default)
    {
        Request = request ?? throw new ArgumentNullException(nameof(request));
        SegmentNavigated = request.RouteSegment;
        Result = result;
    }

    /// <summary>
    /// Creates the result of a failed navigation.
    /// </summary>
    /// <param name="errors">The reasons of the failure.</param>
    /// <exception cref="ArgumentNullException"><paramref name="errors"/> is <see langword="null"/>.</exception>
    public NavigationResult(params IReadOnlyList<string> errors) => this.errors = errors ?? throw new ArgumentNullException(nameof(errors));

    /// <summary>
    /// Converts a typed result to an untyped one.
    /// </summary>
    /// <param name="result">The typed result.</param>
    public static implicit operator NavigationResult(NavigationResult<T> result)
    {
        if (result.Success)
            return new(result.Request, result.Result);
        else
            return new(result.Errors);
    }
}
