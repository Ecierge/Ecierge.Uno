namespace Ecierge.Uno.Navigation.Routing;

using System;

public class InvalidRouteException : Exception
{
    protected InvalidRouteException() { }
    protected InvalidRouteException(string message) : base(message) { }
    protected InvalidRouteException(string message, Exception innerException) : base(message, innerException) { }
}

public class NestedSegmentNotFoundException : InvalidRouteException
{
    protected NestedSegmentNotFoundException() { }
    public NestedSegmentNotFoundException(RouteSegment parentSegment, string nestedSegment)
        : base($"The nested segment '{nestedSegment}' was not found in the parent segment '{parentSegment.Name}'.") { }
    protected NestedSegmentNotFoundException(string message) : base(message) { }
    protected NestedSegmentNotFoundException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>
/// A route reaches a segment whose mandatory data it does not give.
/// </summary>
public class MissingRouteDataException : InvalidRouteException
{
    /// <summary>
    /// Creates the exception without a message.
    /// </summary>
    protected MissingRouteDataException() { }

    /// <summary>
    /// Creates the exception of a segment whose data is missing.
    /// </summary>
    /// <param name="segment">The segment, which has a data segment.</param>
    public MissingRouteDataException(NameSegment segment)
        : base($"The segment '{segment.Name}' needs the value of its data '{segment.DataSegment?.Name}', which the route does not give.") { }

    /// <summary>
    /// Creates the exception with a message.
    /// </summary>
    /// <param name="message">The message.</param>
    protected MissingRouteDataException(string message) : base(message) { }

    /// <summary>
    /// Creates the exception with a message and its cause.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause.</param>
    protected MissingRouteDataException(string message, Exception innerException) : base(message, innerException) { }
}
