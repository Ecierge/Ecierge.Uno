using System.Diagnostics;

namespace Ecierge.Uno.Navigation;

[ImplicitKeys(IsEnabled = false)]
public abstract partial record NavigationRequest(object Sender, Routing.Route Route)
{
    public Guid Id { get; } = Guid.NewGuid();

    /// <summary>
    /// Gets the token that is cancelled when the navigation that the request is a step of was superseded. The default
    /// is never cancelled.
    /// </summary>
    internal CancellationToken Superseded { get; init; }

    /// <summary>
    /// Gets the order in which the navigation that the request is a step of was started in the window, or 0 if the request
    /// is a step of none.
    /// </summary>
    internal long Order { get; init; }

    /// <summary>
    /// Gets the named segment that the request navigates to. For a data segment it is the segment that owns the data.
    /// </summary>
    public abstract NameSegment NameSegment { get; }

    /// <summary>
    /// Gets the segment that the request navigates to.
    /// </summary>
    public abstract RouteSegment RouteSegment { get; }

    /// <summary>
    /// Gets the data of the route without the values of the steps after the one of the request: they are for the pages
    /// below, and the next page that is shown there must not get them. A name that a page around the region or the page of
    /// the request uses too stays.
    /// </summary>
    /// <param name="around">The route of the page around the region, or <see langword="null"/> for the root region.</param>
    /// <returns>The data that the page of the request has.</returns>
    internal INavigationData WithoutDataBelow(Routing.Route? around)
    {
        var index = Route.Segments.ToList().FindIndex(step => step.Segment == RouteSegment);
        if (index < 0) return Route.Data;

        // The value of a dialog is a part of its step
        if (index + 1 < Route.Segments.Length && RouteSegment is DialogSegment && Route.Segments[index + 1] is Routing.DataSegmentInstance) index++;
        var used = Route.Segments.Take(index + 1)
            .Concat(around?.Segments ?? [])
            .OfType<Routing.DataSegmentInstance>()
            .Select(step => step.DataSegment.Name);
        return Route.Data.RemoveRange(
            Route.Segments.Skip(index + 1)
                .OfType<Routing.DataSegmentInstance>()
                .Select(step => step.DataSegment.Name)
                .Except(used, StringComparer.InvariantCultureIgnoreCase)
        );
    }

    /// <summary>
    /// Gets the view map of the segment, or <see langword="null"/> if the segment has no view.
    /// </summary>
    internal abstract ViewMapBase? View { get; }
}

[DebuggerDisplay("{Segment.Name}")]
public record NameSegmentNavigationRequest(
      object Sender
    , NameSegment Segment
    , Routing.Route Route)
    : NavigationRequest(Sender, Route)
{
    public override NameSegment NameSegment => Segment;
    public override RouteSegment RouteSegment => Segment;
    internal override ViewMapBase? View => Segment.ViewMap;
}

[DebuggerDisplay("{NameSegment.Name}/<{Segment.Name}:{RouteDataPrimitive}>")]
public record PrimitiveDataSegmentNavigationRequest(
      object Sender
    , DataSegment Segment
    , string RouteDataPrimitive
    , Routing.Route Route)
    : NavigationRequest(Sender, Route)
{
    public override NameSegment NameSegment => Segment.ParentNameSegment;
    public override RouteSegment RouteSegment => Segment;
    internal override ViewMapBase? View => Segment.ParentNameSegment.ViewMap;

    public TaskDataSegmentNavigationRequest WithDataEntity(Task routeDataTask, INavigationData navigationData)
    {
        var route = Route with { Data = navigationData };
        return new TaskDataSegmentNavigationRequest(Sender, Segment, RouteDataPrimitive, routeDataTask, route) { Superseded = Superseded, Order = Order };
    }
}

[DebuggerDisplay("{NameSegment.Name}/<{Segment.Name}:{RouteDataPrimitive}>")]
public record TaskDataSegmentNavigationRequest(
      object Sender
    , DataSegment Segment
    , string RouteDataPrimitive
    , Task RouteDataTask
    , Routing.Route Route)
    : NavigationRequest(Sender, Route)
{
    public override NameSegment NameSegment => Segment.ParentNameSegment;
    public override RouteSegment RouteSegment => Segment;
    internal override ViewMapBase? View => Segment.ParentNameSegment.ViewMap;
}

[DebuggerDisplay("!{Segment.Name}")]
public record DialogSegmentNavigationRequest : NavigationRequest
{
    internal bool Handle { get; set; } = false;

    /// <summary>
    /// Gets the step of the data of the dialog, or <see langword="null"/> if the dialog has none.
    /// </summary>
    internal Routing.DataSegmentInstance? DataStep { get; init; }

    public DialogSegment Segment { get; init; }
    public RouteSegment ParentSegment { get; init; }

    /// <summary>
    /// Creates a request to open a dialog.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="parentSegment"/> is a dialog segment, but dialogs are not nested.
    /// </exception>
    public DialogSegmentNavigationRequest(
      object sender
    , DialogSegment segment
    , RouteSegment parentSegment
    , Routing.Route route) : base(sender, route)
    {
        if (parentSegment is DialogSegment)
            throw new ArgumentException("Dialogs must not be nested.", nameof(parentSegment));
        Segment = segment;
        ParentSegment = parentSegment;
    }

    /// <inheritdoc />
    /// <exception cref="NotSupportedException">
    /// The parent segment is neither a name segment nor a data segment.
    /// </exception>
    public override NameSegment NameSegment => ParentSegment switch
    {
        NameSegment nameSegment => nameSegment,
        DataSegment dataSegment => dataSegment.ParentNameSegment,
        _ => throw new NotSupportedException("Not supported segment type.")
    };
    public override RouteSegment RouteSegment => Segment;
    internal override ViewMapBase? View => Segment.ViewMap;
}
