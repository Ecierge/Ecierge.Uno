namespace Ecierge.Uno.Navigation.Routing;

using System.Collections.Immutable;
using System.Diagnostics;

/// <summary>
/// One step of a route that was navigated or is about to be navigated.
/// </summary>
public abstract record RouteSegmentInstance()
{
    /// <summary>
    /// Gets the segment of the route tree that the instance stands for.
    /// </summary>
    public abstract RouteSegment Segment { get; }

    /// <summary>
    /// Tells whether the other instance is the same step of a route: the same named or dialog segment, or the same
    /// data segment with the same value. The data that a step carries is not compared, and the value of a data
    /// segment is compared without regard to case, as the data of a route is.
    /// </summary>
    /// <param name="other">The instance to compare with.</param>
    /// <returns><see langword="true"/> if both instances are the same step.</returns>
    public bool IsSameSegmentAs(RouteSegmentInstance? other)
     => (this, other) switch
        {
            (DataSegmentInstance a, DataSegmentInstance b) =>
                a.DataSegment.Name == b.DataSegment.Name
                && string.Equals(a.Primitive, b.Primitive, StringComparison.OrdinalIgnoreCase),
            (DataSegmentInstance, _) or (_, DataSegmentInstance) => false,
            _ => other is not null && IsDialog == other.IsDialog && Segment.Name == other.Segment.Name
        };

    /// <summary>
    /// Gets a value that tells whether the instance stands for a dialog.
    /// </summary>
    public bool IsDialog => Segment is DialogSegment;
}

/// <summary>
/// A step of a route to a named segment.
/// </summary>
/// <param name="NameSegment">The segment.</param>
[DebuggerDisplay("{Segment.Name}")]
public record NameSegmentInstance(NameSegment NameSegment) : RouteSegmentInstance
{
    /// <inheritdoc/>
    public override RouteSegment Segment => NameSegment;
}

/// <summary>
/// A step of a route that gives the value of a data segment.
/// </summary>
/// <param name="DataSegment">The segment.</param>
/// <param name="Primitive">The value of the segment as it is written in a route, for example the id of an entity.</param>
/// <param name="Data">The task that loads the entity of the value, when it is known at this step.</param>
/// <exception cref="InvalidOperationException">The value is empty.</exception>
[DebuggerDisplay("<{Segment.Name}>")]
public record DataSegmentInstance(DataSegment DataSegment, string Primitive, Task? Data) : RouteSegmentInstance
{
    private readonly string primitive = Written(DataSegment, Primitive);

    /// <summary>
    /// Gets the value of the segment as it is written in a route. It is never empty.
    /// </summary>
    /// <exception cref="InvalidOperationException">The value is empty.</exception>
    public string Primitive
    {
        get => primitive;
        init => primitive = Written(DataSegment, value);
    }

    /// <inheritdoc/>
    public override RouteSegment Segment => DataSegment;

    /// <summary>
    /// Gets the handle of the entity that the history keeps with the step, when the data of the route holds another
    /// value under the name of the segment, as with a dialog that uses the name of the data of its page.
    /// </summary>
    internal INavigationEntity? KeptHandle { get; init; }

    // An empty value leaves an empty segment in the text of a route, which is read back as a mistake or as no value
    private static string Written(DataSegment segment, string value)
     => string.IsNullOrEmpty(value)
        ? throw new InvalidOperationException($"The data segment '{segment.Name}' cannot have an empty value, which the text of a route cannot write.")
        : value;
}

/// <summary>
/// A step of a route to a dialog.
/// </summary>
/// <param name="DialogSegment">The segment.</param>
[DebuggerDisplay("#{Segment.Name}")]
public record DialogSegmentInstance(DialogSegment DialogSegment) : RouteSegmentInstance
{
    /// <inheritdoc/>
    public override RouteSegment Segment => DialogSegment;
}

/// <summary>
/// A path through the route tree with the data that the steps of the path carry.
/// </summary>
public record Route
{
    /// <summary>
    /// Gets the steps of the route.
    /// </summary>
    public ImmutableArray<RouteSegmentInstance> Segments { get; init; }

    /// <summary>
    /// Gets the data of the route. It is never <see langword="null"/>; a route without data has
    /// <see cref="NavigationData.Empty"/>.
    /// </summary>
    public INavigationData Data { get; init; }

    /// <summary>
    /// Gets the data that the caller gave when the route was read from a text, built from a segment or created with its
    /// steps, without what the data segments of the route write. The route that a navigator shows keeps it for the
    /// history, and the one of a page inside a dialog keeps what the dialog got. A route that is made from another one, as
    /// <see cref="Join"/> or <see cref="Take"/> make it, keeps it too, except for a name that a data step which the new
    /// route adds writes (see <see cref="Add(DataSegment, string, Task, INavigationData)"/>), as <see cref="WithGiven"/>
    /// leaves it out.
    /// <see cref="Data"/> also holds what the route took from the pages above it, and a dialog replaces that with what
    /// the pages that it is opened over hold. A dialog gets what the caller gave over both, also when the route holds
    /// another value under its name by then.
    /// </summary>
    internal INavigationData Given { get; init; } = NavigationData.Empty;

    /// <summary>
    /// Gives the route with what the caller gave for it. A name that a data segment of the route writes is left out: the
    /// value that is written in the route counts there.
    /// </summary>
    /// <param name="given">The data that the caller gave, or <see langword="null"/> if none was given.</param>
    /// <returns>The route that remembers what was given.</returns>
    internal Route WithGiven(INavigationData? given)
     => this with { Given = given?.RemoveRange(Segments.OfType<DataSegmentInstance>().Select(step => step.DataSegment.Name)) ?? NavigationData.Empty };

    /// <summary>
    /// Gives the route of a page below the pages of another route with what its caller gave for it. Inside a dialog the
    /// route keeps what the caller of the dialog gave, so a page that is requested there later has no say in what the
    /// dialog got.
    /// </summary>
    /// <param name="above">The route of the pages above.</param>
    /// <param name="given">What the caller of the page gave.</param>
    /// <returns>The route that remembers what was given.</returns>
    internal Route WithGivenBelow(Route above, INavigationData given)
     => this with { Given = above.Segments.Any(step => step.IsDialog) ? above.Given : given };

    /// <summary>
    /// Gets the step at the index.
    /// </summary>
    /// <param name="index">The index of the step.</param>
    public RouteSegmentInstance this[int index] => Segments[index];

    /// <summary>
    /// Gets a route without steps and without data.
    /// </summary>
    public static Route Empty => new Route(ImmutableArray<RouteSegmentInstance>.Empty);

    /// <summary>
    /// Creates a route without steps and without data.
    /// </summary>
    public Route() : this(ImmutableArray<RouteSegmentInstance>.Empty) { }

    /// <summary>
    /// Creates a route without steps.
    /// </summary>
    /// <param name="data">The data of the route.</param>
    public Route(INavigationData? data) : this(ImmutableArray<RouteSegmentInstance>.Empty, data) { }

    /// <summary>
    /// Creates a route.
    /// </summary>
    /// <param name="segments">The steps of the route.</param>
    /// <param name="data">The data of the route.</param>
    /// <exception cref="InvalidOperationException">The segments hold more than one dialog.</exception>
    public Route(ImmutableArray<RouteSegmentInstance> segments, INavigationData? data = null)
    {
        segments = segments.IsDefault ? ImmutableArray<RouteSegmentInstance>.Empty : segments;
        if (segments.Count(s => s.IsDialog) > 1)
            throw new InvalidOperationException("Dialog segment cannot be nested.");
        Segments = segments;
        Data = data ?? NavigationData.Empty;
        // Whoever makes a route by hand gives all of its data; the library sets it where it adds data of its own
        Given = Data.RemoveRange(segments.OfType<DataSegmentInstance>().Select(step => step.DataSegment.Name));
    }

    /// <summary>
    /// Writes the route for a log or a debugger. A data segment is shown by its name. Use <see cref="ToPath"/> to
    /// write a route that can be read back.
    /// </summary>
    public override string ToString()
     => string.Join(
            Qualifiers.Separator,
            Segments.Select(s =>
                s switch
                {
                    DialogSegmentInstance d => Qualifiers.Dialog + d.Segment.Name,
                    NameSegmentInstance n => n.Segment.Name,
                    DataSegmentInstance d => d.Segment.Name,
                    _ => null
                })
        );

    /// <summary>
    /// Writes the route as text that can be read back: the name of a named segment, the value of a data segment and
    /// the name of a dialog with the dialog qualifier in front, separated by the segment separator. The characters of
    /// a value that the syntax of a route uses are written as percent escapes (see <see cref="RoutePath"/>).
    /// </summary>
    /// <example>
    /// <code>
    /// Building/3f2a0c4e-5b1d-4e07-9a52-0a8d43f1c6b9/Details/Floors
    /// </code>
    /// </example>
    /// <returns>The text of the route.</returns>
    public string ToPath()
     => string.Join(
            Qualifiers.Separator,
            Segments.Select(s =>
                s switch
                {
                    DataSegmentInstance data => RoutePath.EscapeValue(data.Primitive),
                    { IsDialog: true } dialog => Qualifiers.Dialog + dialog.Segment.Name,
                    _ => s.Segment.Name
                })
        );

    /// <summary>
    /// Tells whether the names of the steps are exactly the given names, each data segment written by its name.
    /// </summary>
    /// <param name="segments">The names of the steps.</param>
    /// <returns><see langword="true"/> if the route consists of exactly these steps.</returns>
    public bool StartsWithSegments(IReadOnlyList<string> segments) =>
        Segments.Select(s =>
            s switch
            {
                DialogSegmentInstance d => Qualifiers.Dialog + d.Segment.Name,
                NameSegmentInstance n => n.Segment.Name,
                DataSegmentInstance d => d.Segment.Name,
                _ => null
            })
        .SequenceEqual(segments);

    /// <summary>
    /// Tells whether the steps of this route are the first steps of the other route, as <see cref="IsPrefixOf"/> does: the
    /// steps are compared by their segments and, for data segments, by their values rather than by their data.
    /// </summary>
    /// <param name="route">The route to compare with.</param>
    /// <returns><see langword="true"/> if this route is not longer than the other and equal to it as far as it goes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="route"/> is <see langword="null"/>.</exception>
    public bool IsSubRouteOf(Route route)
    {
        route = route ?? throw new ArgumentNullException(nameof(route));
        return IsPrefixOf(route);
    }

    /// <summary>
    /// Gets the number of leading steps that this route and the other have in common. Steps are compared by their
    /// segments and, for data segments, by their values.
    /// </summary>
    /// <param name="route">The route to compare with.</param>
    /// <returns>The number of the common leading steps.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="route"/> is <see langword="null"/>.</exception>
    public int CommonPrefixLength(Route route)
    {
        route = route ?? throw new ArgumentNullException(nameof(route));
        var count = Math.Min(Segments.Length, route.Segments.Length);
        var length = 0;
        while (length < count && Segments[length].IsSameSegmentAs(route.Segments[length]))
        {
            length++;
        }

        return length;
    }

    /// <summary>
    /// Tells whether the steps of this route are the first steps of the other route, comparing the steps by their
    /// segments and, for data segments, by their values rather than by their data.
    /// </summary>
    /// <param name="route">The route to compare with.</param>
    /// <returns><see langword="true"/> if this route is a prefix of the other.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="route"/> is <see langword="null"/>.</exception>
    public bool IsPrefixOf(Route route) => CommonPrefixLength(route) == Segments.Length;

    /// <summary>
    /// Tells whether the route has the same pages with the same values, which is how the history tells locations apart.
    /// The text of two routes cannot be compared for that: values are read without regard to case and the names of
    /// segments are not.
    /// </summary>
    internal bool IsSameLocationAs(Route route) => Segments.Length == route.Segments.Length && IsPrefixOf(route);

    /// <summary>
    /// Tells whether the route, which was made for something inside or over a page, is for another value of the page than
    /// the page has, for example for the value 1 when the page has the value 2 or none. A route cannot leave out a
    /// mandatory value, so the page has the value of this route when it has none.
    /// </summary>
    /// <param name="page">The route from the root to the page.</param>
    /// <returns><see langword="true"/> if the page has another value.</returns>
    internal bool IsForOtherValueOf(Route page)
    {
        var length = page.Segments.Length;
        return CommonPrefixLength(page) < length
            || (Segments.Length > length && Segments[length] is DataSegmentInstance { DataSegment.IsMandatory: false });
    }

    /// <summary>
    /// Gets the route up to, but without, the first dialog. The route of a page and the route of a dialog over it
    /// have the same page route.
    /// </summary>
    /// <returns>The route without the dialog and the steps inside it.</returns>
    public Route WithoutDialog()
    {
        for (var index = 0; index < Segments.Length; index++)
        {
            if (Segments[index].IsDialog) return Take(index);
        }

        return this;
    }

    /// <summary>
    /// Keeps the first steps of the route and drops the others, together with the data of the dropped data segments.
    /// </summary>
    /// <param name="count">The number of the steps to keep.</param>
    /// <returns>A new route with the first <paramref name="count"/> steps, or this route if it is not longer.</returns>
    public Route Take(int count)
    {
        if (count < 0 || count >= Segments.Length) return this;
        var dataToRemove =
            Segments.Skip(count).OfType<DataSegmentInstance>().Select(segmentInstance => segmentInstance.DataSegment.Name);
        return Remade(Segments.Take(count).ToImmutableArray(), Data.RemoveRange(dataToRemove));
    }

    /// <summary>
    /// Drops the first steps of the route, up to but not including the given step.
    /// </summary>
    /// <param name="segment">The step that the new route starts with.</param>
    /// <returns>The route that starts with the step, or this route if the step is not in it.</returns>
    public Route TrimHead(RouteSegmentInstance segment)
    {
        var index = Segments.IndexOf(segment);
        if (index == -1) return this;
        var segments = Segments.Skip(index).ToImmutableArray();
        return Remade(segments, Data);
    }

    /// <summary>
    /// Drops the first steps of the route, up to but not including the last step of the other route.
    /// </summary>
    /// <param name="route">The route whose last step the new route starts with.</param>
    /// <returns>The route that starts with the step, or this route if the other route is empty or not a part of it.</returns>
    public Route TrimHead(Route route)
     => route.Segments.IsEmpty ? this : TrimHead(route.Segments[route.Segments.Length - 1]);

    /// <summary>
    /// Gets the last page of the route as a route of its own, which can be shown again inside the pages that it is in: the
    /// page and its value, the entity of the value and what the caller of the page gave. The pages before it are left out
    /// with their data, as they give theirs anew.
    /// </summary>
    /// <returns>The route, which is empty if this one is.</returns>
    internal Route LastPage()
    {
        if (Segments.IsEmpty) return this;

        if (Segments[^1] is not DataSegmentInstance { DataSegment.Name: var name }) return Remade(Segments[^1..], Given);

        return Remade(Segments[^2..], Data.TryGetValue(name, out var value) ? Given.SetItem(name, value) : Given);
    }

    /// <summary>
    /// Adds the value that a page was shown for: the step of its data segment and the handle of its entity. A request
    /// that names a page without its value is for the value that the page has, as a route cannot leave a mandatory value
    /// out.
    /// </summary>
    /// <param name="page">The route of the page with its value, as the region that shows it recorded it.</param>
    /// <returns>This route with the value, or this route if the page does not end with one.</returns>
    internal Route WithValueOf(Route page)
    {
        if (page.Segments is not [.., DataSegmentInstance value]) return this;

        var name = value.DataSegment.Name;
        var data = !Data.ContainsKey(name) && page.Data.TryGetValue(name, out var entity) ? Data.Add(name, entity) : Data;
        return this with { Segments = Segments.Add(value), Data = data };
    }

    /// <summary>
    /// Gets the step of a dialog, which is the first one, and the one of its value if it has one.
    /// </summary>
    /// <param name="steps">The steps from the dialog on.</param>
    /// <returns>The steps of the dialog, without the pages inside it.</returns>
    internal static IEnumerable<RouteSegmentInstance> DialogStepsOf(IEnumerable<RouteSegmentInstance> steps)
     => steps.Take(2).Where((step, index) => index == 0 || step is DataSegmentInstance);

    /// <summary>
    /// Removes all steps after the given step, together with the data of the removed data segments.
    /// </summary>
    /// <param name="segment">The last step to keep.</param>
    /// <returns>The route up to the step, or this route if the step is not in it.</returns>
    public Route TrimTill(RouteSegmentInstance? segment)
    {
        if (segment is null) return this;
        var index = Segments.LastIndexOf(segment);
        if (index < 0) return this;
        return this.Take(index + 1);
    }

    /// <summary>
    /// Removes all steps after the last step of the given segment.
    /// </summary>
    /// <param name="segment">The segment whose last step is the last step to keep.</param>
    /// <returns>The route up to the step, or this route if the segment is not in it.</returns>
    public Route TrimTill(RouteSegment segment)
    {
        var instance = Segments.LastOrDefault(s => s.Segment == segment);
        if (instance is null) return this;
        return this.TrimTill(instance);
    }

    private static RouteSegmentInstance CreateInstance(NameSegment segment)
     => segment is DialogSegment dialog ? new DialogSegmentInstance(dialog) : new NameSegmentInstance(segment);

    /// <summary>
    /// Adds a step to a named or dialog segment.
    /// </summary>
    /// <param name="segment">The segment, which must be nested in the segment of the last step.</param>
    /// <param name="navigationData">The data that the step adds to the route.</param>
    /// <returns>A new route with the step.</returns>
    /// <exception cref="InvalidOperationException">
    /// The segment is not nested in the last segment of the route, or it is a dialog and the route has one already. A
    /// segment that is declared below a data segment is nested in that one, also when the data is optional, so a route
    /// without the value does not lead to it.
    /// </exception>
    public Route Add(NameSegment segment, INavigationData? navigationData = null)
    {
        // A second dialog is refused where the route is made
        if (segment is not DialogSegment && !CanAdd(segment)) throw new InvalidOperationException("Segment is not nested.");
        var data = navigationData is null ? Data : Data.Union(navigationData);
        return Remade(Segments.Add(CreateInstance(segment)), data, supplied: navigationData);
    }

    /// <summary>
    /// Tells whether <see cref="Add(NameSegment, INavigationData?)"/> takes the segment: a dialog, which can be shown
    /// over any page but not over another dialog, or a segment that is nested in the segment of the last step.
    /// </summary>
    /// <param name="segment">The segment.</param>
    /// <returns><see langword="true"/> if the segment can follow the last step of the route.</returns>
    internal bool CanAdd(NameSegment segment)
     => segment is DialogSegment
        ? !Segments.Any(step => step.IsDialog)
        : Segments.LastOrDefault()?.Segment.Nested.Contains(segment) ?? true;

    /// <summary>
    /// Adds the step of a named segment that owns data, followed by the step of its data.
    /// </summary>
    /// <param name="segment">The data segment, whose named segment must be nested in the segment of the last step.</param>
    /// <param name="primitive">The value of the data segment.</param>
    /// <param name="data">The task that loads the entity of the value, if it is known.</param>
    /// <param name="navigationData">The data that the step adds to the route.</param>
    /// <returns>A new route with the two steps.</returns>
    /// <exception cref="InvalidOperationException">The segment is not nested in the last segment of the route.</exception>
    public Route Add(DataSegment segment, string primitive, Task? data = null, INavigationData? navigationData = null)
    {
        // A dialog can be shown over any page, so it need not be nested
        bool isNested = segment.ParentNameSegment is DialogSegment
            || (Segments.LastOrDefault()?.Segment.Nested.Contains(segment.ParentNameSegment) ?? true);
        if (!isNested) throw new InvalidOperationException("Segment is not nested.");

        var segments = Segments.AddRange(
                CreateInstance(segment.ParentNameSegment),
                new DataSegmentInstance(segment, primitive, data)
            );
        var merged = navigationData is null ? Data : Data.Union(navigationData);
        if (data is not null && !merged.ContainsKey(segment.Name))
        {
            merged = merged.Add(segment.Name, data);
        }

        return Remade(segments, merged, segment.Name, navigationData);
    }

    /// <summary>
    /// Appends the steps of another route.
    /// </summary>
    /// <param name="route">The route to append, whose first segment must be nested in the segment of the last step.</param>
    /// <returns>
    /// A new route with the steps and the data of both routes. What the caller gave for this route is kept, except for a
    /// name that a data segment of the appended route writes: the value that is written in the route counts there.
    /// </returns>
    /// <exception cref="InvalidOperationException">The first segment is not nested in the last segment of the route.</exception>
    public Route Join(Route route)
    {
        bool isNested = Segments.LastOrDefault()?.Segment.Nested.Contains(route.Segments.FirstOrDefault()?.Segment) ?? true;
        if (!isNested) throw new InvalidOperationException("Segment is not nested.");

        // What the caller gave for the appended route stays as it is: its dialog gets it over the pages before it
        var written = route.Segments.OfType<DataSegmentInstance>().Select(step => step.DataSegment.Name);
        return new(Segments.AddRange(route.Segments), Data.Union(route.Data)) { Given = Given.RemoveRange(written).Union(route.Given) };
    }

    /// <summary>
    /// Replaces the last step with a step to another named segment.
    /// </summary>
    /// <param name="segment">The segment, which must be nested in the segment of the step before the last.</param>
    /// <returns>A new route.</returns>
    /// <exception cref="InvalidOperationException">The segment is not nested in the segment of the step before the last.</exception>
    public Route ReplaceLast(NameSegment segment)
    {
        var baseSegments = Segments.SkipLast(1).ToList();
        bool isNested = baseSegments.LastOrDefault()?.Segment.Nested.Contains(segment) ?? true;
        if (!isNested) throw new InvalidOperationException("Segment is not nested.");
        baseSegments.Add(CreateInstance(segment));
        return Remade(baseSegments.ToImmutableArray(), Data);
    }

    /// <summary>
    /// Replaces the last step with the steps of a named segment that owns data and of its data.
    /// </summary>
    /// <param name="segment">The data segment, whose named segment must be nested in the segment of the step before the last.</param>
    /// <param name="primitive">The value of the data segment.</param>
    /// <param name="data">The task that loads the entity of the value, if it is known.</param>
    /// <returns>A new route.</returns>
    /// <exception cref="InvalidOperationException">The segment is not nested in the segment of the step before the last.</exception>
    public Route ReplaceLast(DataSegment segment, string primitive, Task? data)
    {
        var baseSegments = Segments.SkipLast(1).ToList();
        bool isNested = baseSegments.LastOrDefault()?.Segment.Nested.Contains(segment.ParentNameSegment) ?? true;
        if (!isNested) throw new InvalidOperationException("Segment is not nested.");

        baseSegments.Add(CreateInstance(segment.ParentNameSegment));
        baseSegments.Add(new DataSegmentInstance(segment, primitive, data));
        return Remade(baseSegments.ToImmutableArray(), Data, segment.Name);
    }

    // A route with other steps and data that is made from this one keeps what the caller gave, except for the name that a
    // data step that it adds writes: the value that is written in the route counts over the one that was given under the name.
    // The data that the caller supplies for the new step is given as well, and counts over what was given under its names
    private Route Remade(ImmutableArray<RouteSegmentInstance> segments, INavigationData data, string? written = null, INavigationData? supplied = null)
    {
        var given = supplied is null ? Given : Given.RemoveRange(supplied.Keys).Union(supplied);
        return new(segments, data) { Given = written is null ? given : given.Remove(written) };
    }

    /// <summary>
    /// Gets the last step that is a named or dialog segment, or the named segment of the data segment that the route
    /// ends with.
    /// </summary>
    public NameSegmentInstance? LastNamedSegment =>
        this.Segments.LastOrDefault() switch
        {
            NameSegmentInstance n => n,
            DialogSegmentInstance d => new NameSegmentInstance(d.DialogSegment),
            DataSegmentInstance when Segments.Length > 1 => Segments[Segments.Length - 2] switch
            {
                NameSegmentInstance owner => owner,
                DialogSegmentInstance owner => new NameSegmentInstance(owner.DialogSegment),
                _ => null
            },
            _ => null
        };

    /// <summary>
    /// Gets the steps that a navigator is asked to navigate to: a segment followed by its data segment is one step.
    /// The step of the data stands for a named segment, and the step of a dialog stands for its data, because a dialog
    /// is shown by a navigator of its own.
    /// </summary>
    internal ImmutableArray<RouteSegmentInstance> GetNavigatableSegments()
    {
        if (Segments.Length < 2) return Segments;

        var steps = ImmutableArray.CreateBuilder<RouteSegmentInstance>(Segments.Length);
        for (var i = 0; i < Segments.Length; i++)
        {
            var isStoodFor = Segments[i] switch
            {
                DataSegmentInstance => i > 0 && Segments[i - 1] is DialogSegmentInstance,
                DialogSegmentInstance => false,
                _ => i + 1 < Segments.Length && Segments[i + 1] is DataSegmentInstance
            };
            if (!isStoodFor) steps.Add(Segments[i]);
        }

        return steps.ToImmutable();
    }
}
