using System.Collections.Immutable;
using Ecierge.Uno.Navigation.Routing;

using Microsoft.Extensions.DependencyInjection;

namespace Ecierge.Uno.Navigation
{
    public abstract record RouteSegment(string Name)
    {
        internal RouteSegment ParentSegment { get; set; } = null!;
        internal NameSegment ParentNameSegment
        {
            get
            {
                while (ParentSegment is not NameSegment)
                {
                    ParentSegment = ParentSegment.ParentSegment;
                }
                return (NameSegment)ParentSegment;
            }
        }

        public abstract ImmutableArray<NameSegment> Nested { get; protected init; }
        public abstract ImmutableArray<NameSegment> NestedAfterData { get; }

        /// <summary>
        /// Gets the segment that is nested in this one by its name.
        /// </summary>
        /// <exception cref="NestedSegmentNotFoundException">
        /// No segment nested in this one has the name <paramref name="name"/>.
        /// </exception>
        public NameSegment this[string name]
        {
            get
            {
                var segment = Nested.FirstOrDefault(s => s.Name == name);
                if (segment is not null) return segment;
                throw new NestedSegmentNotFoundException(this, name);
            }
        }
    }

    public record NameSegment : RouteSegment
    {
        public bool IsDefault { get; init; } = false;
        public bool HasData => DataSegment is not null;
        public bool HasMandatoryData => DataSegment is not null && DataSegment.IsMandatory;
        public ImmutableArray<string> Permissions { get; init; } = ImmutableArray<string>.Empty;
        public ViewMapBase? ViewMap { get; set; }
        public DataSegment? DataSegment { get; private init; }
        public override ImmutableArray<NameSegment> Nested { get; protected init; } = ImmutableArray<NameSegment>.Empty;
        public override ImmutableArray<NameSegment> NestedAfterData => DataSegment is not null ? DataSegment.Nested : Nested;

        /// <summary>
        /// Gets the text that the user sees for the segment, for example in a breadcrumb, or the key of a localized
        /// resource with that text. Without a title the user sees the name of the segment.
        /// </summary>
        /// <remarks>
        /// When the application registers an <see cref="Microsoft.Extensions.Localization.IStringLocalizer"/>, the
        /// title is looked up in it first: a resource found under the title is shown instead of it.
        /// </remarks>
        /// <example>
        /// <code>
        /// new NameSegment("Staff", views[typeof(StaffPage)]) { Title = "Account users" }
        /// </code>
        /// </example>
        public string? Title { get; init; }

        /// <summary>
        /// Gets a value that tells whether the segment is a breadcrumb, is left out of the breadcrumbs or hides all of
        /// them. A segment is a breadcrumb by default.
        /// </summary>
        public BreadcrumbVisibility Breadcrumb { get; init; }

        /// <summary>
        /// Creates a segment that carries data.
        /// </summary>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="dataSegment"/> is <see langword="null"/>.
        /// </exception>
        public NameSegment(string name, ViewMapBase? view, DataSegment dataSegment, params ImmutableArray<string> permissions) : base(name)
        {
            ViewMap = view;
            dataSegment = dataSegment ?? throw new ArgumentNullException(nameof(dataSegment));
            IsDefault = false;
            if (dataSegment is not null)
            {
                DataSegment = dataSegment;
                dataSegment.ParentSegment = this;
            }
            if (!permissions.IsDefaultOrEmpty)
            {
                Permissions = permissions;
            }
        }

        public NameSegment(string name, ViewMapBase? view = null, bool isDefault = false, ImmutableArray<string> permissions = default, ImmutableArray<NameSegment> nested = default) : base(name)
        {
            ViewMap = view;
            IsDefault = isDefault;
            if (!permissions.IsDefaultOrEmpty)
            {
                Permissions = permissions;
            }
            if (!nested.IsDefaultOrEmpty)
            {
                Nested = nested;
                foreach (var segment in nested) segment.ParentSegment = this;
            }

        }

        /// <summary>
        /// Builds the route that navigates to this segment, and from it through the default nested segments down to a
        /// page.
        /// </summary>
        /// <param name="serviceProvider">The services, which give the data map of the data segment.</param>
        /// <param name="data">
        /// The data of the segment: the value of the data segment, or the data of a whole route that holds the value
        /// under the name of the data segment.
        /// </param>
        /// <returns>The route. A data segment that is not mandatory is left out when no data is given for it.</returns>
        /// <exception cref="ArgumentNullException">The data segment is mandatory and <paramref name="data"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">
        /// The data segment of this segment or of a default segment below is mandatory and the data of the route has no
        /// value for it, or <paramref name="data"/> is a task that has not succeeded, which does not know the value of its
        /// entity.
        /// </exception>
        /// <exception cref="NotSupportedException">A data map does not support the data.</exception>
        /// <exception cref="InvalidOperationException">
        /// A data segment has no data map and its value is not text, so it cannot be written in a route, or a segment has
        /// more than one default segment.
        /// </exception>
        public Routing.Route BuildDefaultRoute(IServiceProvider serviceProvider, object? data = null)
        {
            var list = new List<RouteSegmentInstance> {
                this switch
                {
                    DialogSegment dialog => new DialogSegmentInstance(dialog),
                    _ =>new NameSegmentInstance(this)
                }
            };
            INavigationData navigationData = data as INavigationData ?? NavigationData.Empty;
            // The loader of an entity also needs the values of the pages around; the route holds only what was given
            var around = RouteAround(serviceProvider, isDialog: this is DialogSegment);
            if (DataSegment is { } dataSegment)
            {
                // The data is the value of the segment, or the data of a whole route that has a value for the segment
                if (data is not null && (data is not INavigationData given || given.ContainsKey(dataSegment.Name)))
                {
                    // A value that is given alone goes to where the data of a whole route has it. The route that its
                    // entity is part of is the one of the navigator that builds it
                    if (data is not INavigationData)
                    {
                        navigationData = navigationData.SetItem(
                            dataSegment.Name,
                            dataSegment.DataMap is { } mapType
                                ? ((INavigationDataMap)serviceProvider.GetRequiredService(mapType))
                                    .CreateEntity(
                                        data,
                                        data: (around?.Data ?? NavigationData.Empty)
                                            .AsSeenBy(dataSegment, serviceProvider, StepsOver(around, list))
                                            .Remove(dataSegment.Name)
                                    )
                                : data
                        );
                    }

                    navigationData = AppendValue(dataSegment, serviceProvider, list, navigationData, around);
                    AddDefaults(dataSegment);
                }
                else if (dataSegment.IsMandatory)
                {
                    // Only a segment whose data is optional is left out when there is no value for it
                    throw data is null
                        ? new ArgumentNullException(nameof(data), "Data is mandatory.")
                        : new ArgumentException($"The data holds no value for the mandatory data segment '{dataSegment.Name}'.", nameof(data));
                }
            }
            else
            {
                AddDefaults(this);
            }

            void AddDefaults(RouteSegment segment)
            {
                var (withDefaults, missing) = AppendDefaultSegments(
                    segment, parent => parent.Nested.SingleOrDefault(s => s.IsDefault), serviceProvider, list, navigationData, around
                );
                if (missing is not null)
                    throw new ArgumentException($"The data holds no value for the mandatory data segment '{missing.DataSegment!.Name}' of the default segment '{missing.Name}'.", nameof(data));
                navigationData = withDefaults;
            }
            return new Routing.Route(list.ToImmutableArray(), navigationData).WithGiven(data as INavigationData);
        }

        /// <summary>
        /// The data over the data around it: a name that both have keeps the value of the first.
        /// </summary>
        private static INavigationData Over(INavigationData data, Routing.Route? around)
         => around?.Data.Union(data) ?? data;

        /// <summary>
        /// The steps of a route after the steps of the pages around it.
        /// </summary>
        private static IEnumerable<RouteSegmentInstance> StepsOver(Routing.Route? around, IEnumerable<RouteSegmentInstance> steps)
         => around is null ? steps : around.Segments.Concat(steps);

        /// <summary>
        /// The route that an entity is part of is the one of the navigator that builds it and of the navigators around
        /// it, so a view without a view model gives the values too. The data that the view model of the page was
        /// created with adds what no route holds yet; the nearest value of a name wins. A dialog is opened over the
        /// innermost region, which can be below the navigator that builds its route, so for a dialog the values are
        /// taken from there. The steps are the ones of the nearest navigator, which has the pages of the navigators
        /// above it.
        /// </summary>
        private static Routing.Route? RouteAround(IServiceProvider serviceProvider, bool isDialog)
        {
            if (isDialog && serviceProvider.GetInstance<Navigator>()?.LeafNavigator is { } leaf)
                serviceProvider = leaf.ServiceProvider;

            var nearest = serviceProvider.GetInstance<Navigator>();
            var sources = new List<INavigationData?>();
            for (var navigator = nearest; navigator is not null; navigator = navigator.Parent)
            {
                sources.Add(navigator.Route.Data);
            }

            sources.Add(serviceProvider.GetInstance<INavigationData>());

            INavigationData around = NavigationData.Empty;
            foreach (var (name, value) in sources.OfType<INavigationData>().SelectMany(data => data))
            {
                if (!around.ContainsKey(name)) around = around.Add(name, value);
            }

            return around.Count > 0 ? new Routing.Route(nearest?.Route.Segments ?? ImmutableArray<RouteSegmentInstance>.Empty, around) : null;
        }

        /// <summary>
        /// Completes the steps of a route below the segment: a segment that has data is followed by its value when the
        /// route holds it, and a segment that has a default nested segment is followed by it. A segment whose optional
        /// data the route does not hold ends the route.
        /// </summary>
        /// <param name="segment">The last segment of the steps.</param>
        /// <param name="defaultOf">Finds the default segment among the nested segments of a segment.</param>
        /// <param name="serviceProvider">The services, which give the data maps.</param>
        /// <param name="steps">The steps of the route, to which the values and the default segments are added.</param>
        /// <param name="data">The data of the route.</param>
        /// <param name="around">
        /// The route of the pages around, whose data the loaders get besides the data of the route and is not added to
        /// it, and whose steps come before the steps of the route.
        /// </param>
        /// <returns>
        /// The data of the route with the handles of the entities of the added values, and the segment whose mandatory
        /// data the route does not hold, if there is one.
        /// </returns>
        internal static (INavigationData Data, NameSegment? Missing) AppendDefaultSegments(
            RouteSegment segment,
            Func<RouteSegment, NameSegment?> defaultOf,
            IServiceProvider serviceProvider,
            List<RouteSegmentInstance> steps,
            INavigationData data,
            Routing.Route? around = null
        )
        {
            while (true)
            {
                if (segment is NameSegment { DataSegment: { } dataSegment } owner)
                {
                    if (!data.ContainsKey(dataSegment.Name))
                        return (data, dataSegment.IsMandatory ? owner : null);

                    data = AppendValue(dataSegment, serviceProvider, steps, data, around);
                    segment = dataSegment;
                }
                else if (defaultOf(segment) is { } defaultSegment)
                {
                    steps.Add(new NameSegmentInstance(defaultSegment));
                    segment = defaultSegment;
                }
                else
                {
                    return (data, null);
                }
            }
        }

        /// <summary>
        /// Adds the step of a data segment to a route with the value that the data of the route holds for it.
        /// </summary>
        /// <param name="dataSegment">The data segment, which the data holds a value for.</param>
        /// <param name="serviceProvider">The services, which give the data map of the segment.</param>
        /// <param name="steps">The steps of the route, to which the value is added.</param>
        /// <param name="data">The data of the route.</param>
        /// <param name="around">
        /// The route of the pages around, whose data the loader gets besides the data of the route and is not added to
        /// it, and whose steps come before the steps of the route.
        /// </param>
        /// <returns>
        /// The data of the route. It holds the handle of the entity, which is loaded when somebody needs the entity, or
        /// the text as it is when the segment has no data map.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// The data segment has no data map and the value is not text, so it cannot be written in a route.
        /// </exception>
        internal static INavigationData AppendValue(
            DataSegment dataSegment,
            IServiceProvider serviceProvider,
            List<RouteSegmentInstance> steps,
            INavigationData data,
            Routing.Route? around = null
        )
        {
            if (dataSegment.DataMap is not { } mapType)
            {
                var text = data[dataSegment.Name] as string
                    ?? throw new InvalidOperationException($"The data segment '{dataSegment.Name}' has no data map, so its value has to be text.");
                steps.Add(new DataSegmentInstance(dataSegment, text, null));
                return data;
            }

            var map = (INavigationDataMap)serviceProvider.GetRequiredService(mapType);
            var entity = map.GetEntity(Over(data, around).AsSeenBy(dataSegment, serviceProvider, StepsOver(around, steps)), dataSegment.Name);
            steps.Add(new DataSegmentInstance(dataSegment, entity.Primitive, null));
            return data.SetItem(dataSegment.Name, entity);
        }
    }

    public record DataSegment : RouteSegment
    {
        public bool IsMandatory { get; init; } = true;
        public Type? DataMap { get; private init; }
        public override ImmutableArray<NameSegment> Nested { get; protected init; }
        public override ImmutableArray<NameSegment> NestedAfterData => Nested;
        public DataSegment(string name, Type? dataMap, bool isMandatory = true, params NameSegment[] nested) : base(name)
        {
            DataMap = dataMap;
            IsMandatory = isMandatory;
            if (nested is not null)
            {
                Nested = nested.ToImmutableArray();
                foreach (var segment in nested) segment.ParentSegment = this;
            }
        }
    }

    public record DialogSegment : NameSegment
    {
        /// <summary>
        /// Creates the segment of a dialog that has data.
        /// </summary>
        /// <param name="name">The name of the segment in a route.</param>
        /// <param name="view">The view of the dialog.</param>
        /// <param name="data">The data segment of the dialog.</param>
        /// <exception cref="ArgumentNullException"><paramref name="data"/> is <see langword="null"/>.</exception>
        public DialogSegment(string name, ViewMapBase view, DataSegment data) : base(name, view, data) { }
        public DialogSegment(string name, ViewMapBase? view = null, ImmutableArray<NameSegment> nested = default) : base(name, view, false, default, nested) { }
    }
}

namespace Ecierge.Uno.Navigation.Helpers
{
    public static class Segments
    {
        private static Type DialogSegmentType = typeof(DialogSegment);

        /// <summary>
        /// Merges the segments that have the same name, and orders the segments by their names.
        /// </summary>
        /// <exception cref="InvalidOperationException">Two segments of the same name cannot be merged.</exception>
        public static ImmutableArray<NameSegment> Merge(IEnumerable<NameSegment> segments)
         => [.. MergeByName(segments).OrderBy(segment => segment.Name)];

        /// <summary>
        /// Merges the segments that have the same name. A merged segment takes the place of the first one of its name.
        /// </summary>
        private static IEnumerable<NameSegment> MergeByName(IEnumerable<NameSegment> segments)
         => segments.GroupBy(segment => segment.Name).Select(sameName => sameName.Aggregate(Merge));

        /// <summary>
        /// Merges two segments of the same name into one that has the nested segments of both. The merged segment has
        /// the title that one of them or both have, the greater <see cref="BreadcrumbVisibility"/> of the two and the
        /// permissions of both, and it is the default segment when one of them is. Nested segments of the same name are
        /// merged by the same rules, on every level.
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// One of the segments is a dialog, the names differ, only one of the segments has data, both have view maps or
        /// titles that differ, both have data and their data segments cannot be merged, or two nested segments of the same
        /// name cannot be merged.
        /// </exception>
        public static NameSegment Merge(NameSegment a, NameSegment b)
        {
            if (a.GetType() == DialogSegmentType || b.GetType() == DialogSegmentType)
                throw new InvalidOperationException($"Dialog segments cannot be merged: the segment '{a.Name}' is registered more than once.");
            if (a.Name != b.Name)
                throw new InvalidOperationException($"Segments must have the same name to be merged: '{a.Name}' and '{b.Name}' differ.");
            if (a.HasData != b.HasData)
                throw new InvalidOperationException($"Segments must both have data or nested to be merged: the segment '{a.Name}' is registered with data and without it.");
            if (a.ViewMap is not null && b.ViewMap is not null && a.ViewMap != b.ViewMap)
                throw new InvalidOperationException($"Segments must have the same view map to be merged: the segment '{a.Name}' is registered with '{a.ViewMap.View.Name}' and with '{b.ViewMap.View.Name}'.");
            if (a.Title is not null && b.Title is not null && !string.Equals(a.Title, b.Title, StringComparison.Ordinal))
                throw new InvalidOperationException($"Segments must have the same title to be merged: the segment '{a.Name}' is registered as '{a.Title}' and as '{b.Title}'.");

            var viewMap = a.ViewMap ?? b.ViewMap;
            // The constructors do not take these, so the merged segment would lose them
            var title = a.Title ?? b.Title;
            // A registration that says nothing is Visible, so the one that hides something wins
            var breadcrumb = a.Breadcrumb > b.Breadcrumb ? a.Breadcrumb : b.Breadcrumb;
            // As with the breadcrumb, a registration that says nothing is no default segment
            var isDefault = a.IsDefault || b.IsDefault;
            var permissions = a.Permissions.Union(b.Permissions).ToImmutableArray();
            if (a.HasData)
            {
                var dataSegment = Merge(a.DataSegment!, b.DataSegment!);
                return new NameSegment(a.Name, viewMap, dataSegment, permissions) { IsDefault = isDefault, Title = title, Breadcrumb = breadcrumb };
            }
            else
            {
                var nested = MergeByName(a.Nested.Concat(b.Nested)).ToImmutableArray();
                return new NameSegment(a.Name, viewMap, isDefault, permissions, nested) { Title = title, Breadcrumb = breadcrumb };
            }
        }

        /// <summary>
        /// Merges two data segments of the same name and data map into one that has the nested segments of both, merging
        /// those of the same name.
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// The names or the data maps of the segments differ, only one of them is mandatory, or two nested segments of the
        /// same name cannot be merged.
        /// </exception>
        public static DataSegment Merge(DataSegment a, DataSegment b)
        {
            if (a.Name != b.Name)
                throw new InvalidOperationException($"Data segments must have the same name to be merged: '{a.Name}' and '{b.Name}' differ.");
            if (a.IsMandatory != b.IsMandatory)
                throw new InvalidOperationException($"Data segments must both be mandatory or optional to be merged: the value '{a.Name}' is registered as mandatory and as optional.");
            if (a.DataMap != b.DataMap)
                throw new InvalidOperationException($"Segments must have the same data map to be merged: the data maps of the value '{a.Name}' differ.");

            var nested = MergeByName(a.Nested.Concat(b.Nested)).ToArray();
            return new DataSegment(a.Name, a.DataMap, a.IsMandatory, nested);
        }
    }
}
