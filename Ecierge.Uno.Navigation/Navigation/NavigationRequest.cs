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
    /// Gets what tells whether the navigation that the request is a step of has left what the step goes on from, for
    /// example because another page has replaced it. The default is that it has not.
    /// </summary>
    internal Func<bool>? IsLeft { get; init; }

    /// <summary>
    /// Gets a value that tells whether nobody waits for the page of the request any more, so that it is not created.
    /// </summary>
    internal bool IsGivenUp => Superseded.IsCancellationRequested || IsLeft?.Invoke() == true;

    /// <summary>
    /// Gets the named segment that the request navigates to. For a data segment it is the segment that owns the data.
    /// </summary>
    public abstract NameSegment NameSegment { get; }

    /// <summary>
    /// Gets the segment that the request navigates to.
    /// </summary>
    public abstract RouteSegment RouteSegment { get; }

    /// <summary>
    /// Gets the step of the route after the segment of the request, or <see langword="null"/> if the route ends with the
    /// segment.
    /// </summary>
    internal Routing.RouteSegmentInstance? NextStep => Route.Segments.SkipWhile(step => step.Segment != RouteSegment).ElementAtOrDefault(1);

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
        return new TaskDataSegmentNavigationRequest(Sender, Segment, RouteDataPrimitive, routeDataTask, route) { Superseded = Superseded, IsLeft = IsLeft };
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
    /// <summary>
    /// Gets a value that tells whether the navigator of the dialog itself gets the request, and not the one that the dialog
    /// is requested through.
    /// </summary>
    internal bool Handle { get; init; }

    /// <summary>
    /// Gets what gives the route of the request with the data that the dialog gets over a page, from the route of the page.
    /// The page under the dialog can change until the dialog is opened. The default is the route as it is.
    /// </summary>
    internal Func<Routing.Route, Routing.Route>? OpenedOver { get; init; }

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
