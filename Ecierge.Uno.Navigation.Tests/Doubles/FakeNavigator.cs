namespace Ecierge.Uno.Navigation.Tests.Doubles;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Navigators;

using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Decides what the fake navigators do: which segments have a region inside their view, and which requests fail.
/// </summary>
internal sealed class FakeRegionPlan
{
    /// <summary>
    /// Gets or sets the type of the navigator of the region inside the view of a segment, or
    /// <see langword="null"/> if the view has no region. By default every segment that has nested segments has one.
    /// </summary>
    public Func<NameSegment, Type?> ChildNavigatorType { get; set; } =
        segment => segment.Nested.Length > 0 || segment.DataSegment is { Nested.Length: > 0 }
            ? typeof(FakeNavigator)
            : null;

    /// <summary>
    /// Gets or sets a function that may give a result of its own for a request, for example a failure.
    /// </summary>
    public Func<FakeNavigator, NavigationRequest, NavigationResult?>? Intercept { get; set; }

    /// <summary>
    /// Gets or sets a function that may hold the creation of a page back until its task ends; a task that fails fails
    /// the creation.
    /// </summary>
    public Func<FakeNavigator, NavigationRequest, Task?>? Hold { get; set; }

    /// <summary>
    /// Gets or sets which navigators can empty their regions. By default none can, as the navigators of the library
    /// that do not override <see cref="Navigator.TryClearContent"/>. A test that needs a view taken out, as a content
    /// control does, lets them.
    /// </summary>
    public Func<FakeNavigator, bool> CanClear { get; set; } = _ => false;

    /// <summary>
    /// Gets or sets which views are never loaded, as a view that the platform could not show.
    /// </summary>
    public Func<NameSegment, bool> NeverLoads { get; set; } = _ => false;

    /// <summary>
    /// Gets or sets a function that may give the task that the load of a view takes; a task that fails with a
    /// <see cref="TimeoutException"/> is a view that was not loaded in time.
    /// </summary>
    public Func<NameSegment, Task?>? Loading { get; set; }

    /// <summary>
    /// Gets or sets the items of a selector whose pages need one more layout before they attach their regions. A test
    /// attaches such a region with <see cref="FakeSelectorNavigator.AttachRegion"/>.
    /// </summary>
    public Func<NameSegment, bool> AttachesLate { get; set; } = _ => false;

    /// <summary>
    /// Gets or sets a function that gives what a dialog shows for its request, as the view of a real dialog.
    /// </summary>
    public Func<NavigationRequest, object?>? DialogContent { get; set; }

    /// <summary>
    /// Gets the requests of all the navigators in the order in which they were navigated.
    /// </summary>
    public List<(FakeNavigator Navigator, NavigationRequest Request)> Navigated { get; } = new();

    /// <summary>
    /// Gets the navigators that have been created from the doubles. The library holds the navigator of a region weakly,
    /// because in an application the control of the region keeps it alive; the doubles have no controls, so without
    /// this list a garbage collection during a test would take a region or a dialog away.
    /// </summary>
    public List<Navigator> Alive { get; } = new();
}

/// <summary>
/// A navigator without a control. It records its requests, and attaches the region that the view of the navigated
/// segment would attach, as the control navigators do when their content is loaded.
/// </summary>
internal class FakeNavigator : Navigator
{
    private bool lastResultWasSkipped;

    public FakeNavigator(IServiceProvider serviceProvider) : base(serviceProvider)
    {
        Plan = serviceProvider.GetRequiredService<FakeRegionPlan>();
        Plan.Alive.Add(this);
    }

    public FakeRegionPlan Plan { get; }

    public List<NavigationRequest> Requests { get; } = new();

    /// <summary>Gets the name of the segment that the navigator navigated to last.</summary>
    public string? NavigatedName { get; private set; }

    protected override async ValueTask<NavigationResult> NavigateCoreAsync(NavigationRequest request)
    {
        Requests.Add(request);
        Plan.Navigated.Add((this, request));
        if (Plan.Hold?.Invoke(this, request) is { } hold) await hold;

        // The view model of the page that owns the entity starts loading it, as the real navigator does
        if (request is PrimitiveDataSegmentNavigationRequest dataRequest
            && request.Route.Data.TryGetValue(dataRequest.Segment.Name, out var held)
            && held is INavigationEntity entity)
        {
            _ = entity.LoadTask;
        }
        var result = Plan.Intercept?.Invoke(this, request) ?? new NavigationResult(request);
        // As a view that navigates away while it is created, which the real navigator does not put into its control
        if (result.Success && request.IsReplaced) return SupersededResult();

        lastResultWasSkipped = result.IsSkipped;
        if (result.Success)
        {
            NavigatedName = request.NameSegment.Name;
        }

        return result;
    }

    /// <summary>Gets how many times the region was emptied.</summary>
    public int ClearCount { get; private set; }

    protected override bool TryClearContent()
    {
        if (!Plan.CanClear(this)) return false;

        ClearCount++;
        NavigatedName = null;
        return true;
    }

    protected override async ValueTask WaitForVisualTree(CancellationToken cancellationToken)
    {
        // As the navigators of the library, which read the view of the page from its control
        if (!Dispatcher.HasThreadAccess) throw new InvalidOperationException("The view is read off the thread of the user interface.");

        if (Route.LastNamedSegment?.NameSegment is { } shown)
        {
            // A view that was replaced before it was loaded never loads: the wait ends with the navigation
            if (Plan.Loading?.Invoke(shown) is { } loading) await loading.WaitAsync(cancellationToken);
            if (Plan.NeverLoads(shown)) throw new TimeoutException($"The view of '{shown.Name}' was not loaded.");
        }

        if (!lastResultWasSkipped
            && Route.LastNamedSegment?.NameSegment is { } segment
            && Plan.ChildNavigatorType(segment) is not null)
        {
            AttachRegion();
        }
    }

    /// <summary>
    /// Attaches the region inside the page that is shown, as the page does when it is loaded.
    /// </summary>
    /// <returns>The navigator of the region.</returns>
    public Navigator AttachRegion()
    {
        var page = Route.LastNamedSegment!.NameSegment;
        return Scope.CreateScope(this, page, Plan.ChildNavigatorType(page)!).Region.Navigator;
    }
}

/// <summary>
/// A navigator of a selector without a control: it keeps the name that is selected, and shows and hides the pages of
/// the items. A page is created once, so it attaches the region inside it only when it is shown for the first time.
/// </summary>
internal sealed class FakeSelectorNavigator : SelectorNavigator<Microsoft.UI.Xaml.FrameworkElement>
{
    private readonly FakeRegionPlan plan;

    public FakeSelectorNavigator(IServiceProvider serviceProvider) : base(serviceProvider)
    {
        plan = serviceProvider.GetRequiredService<FakeRegionPlan>();
        plan.Alive.Add(this);
    }

    /// <summary>
    /// The regions of the pages by the names of their items, which the controls of the pages keep alive.
    /// </summary>
    private readonly Dictionary<string, NavigationScope> regions = new();

    public string Selected { get; private set; } = string.Empty;

    /// <summary>
    /// Gets or sets the name of the page that the region inside the selected item still shows, as a region that was
    /// kept while another item was selected.
    /// </summary>
    public string? KeptPage { get; set; }

    protected override string SelectedName => Selected;

    // As a navigation view does, which reads its selected item from the control to answer
    internal override bool KeepsContent(NavigationRequest request)
     => Dispatcher.HasThreadAccess
        ? base.KeepsContent(request)
        : throw new InvalidOperationException("The control is read off the thread of the user interface.");

    /// <summary>Does what a selector does when the user selects the item of a segment.</summary>
    public ValueTask<NavigationResponse> SelectByUserAsync(string name)
     => this.NavigateSelectedAsync(this, Region.Segment.NestedAfterData.Single(segment => segment.Name == name));

    /// <summary>
    /// Gets or sets what runs while the item of a segment is selected, before the navigator knows the new route.
    /// </summary>
    public Action<NameSegment>? Selecting { get; set; }

    protected override NavigationResult SelectItem(NavigationRequest request)
    {
        // The item is selected already, so the region keeps what is shown below it, as the selectors of the library do
        if (KeepsContent(request)) return new NavigationResult(request, isSkipped: true);

        // As a control, which raises no event when the item that it shows is selected again
        if (Selected != request.NameSegment.Name)
        {
            Selected = request.NameSegment.Name;
            Selecting?.Invoke(request.NameSegment);
        }

        return new NavigationResult(request);
    }

    /// <summary>
    /// Does what a selector does when its control has a selection already as the region is attached: it takes the item
    /// as the one that it shows.
    /// </summary>
    /// <param name="name">The name of the segment of the item.</param>
    public void RestoreSelection(string name)
    {
        if (TryRestoreShown(Region.Segment.NestedAfterData.Single(s => s.Name == name), ItemPages.GetValueOrDefault(name).Route)) Selected = name;
    }

    /// <summary>
    /// Attaches the region inside the page of an item, as the page does when it is laid out.
    /// </summary>
    /// <param name="name">The name of the segment of the item.</param>
    /// <returns>The navigator of the region.</returns>
    public Navigator AttachRegion(string name)
    {
        var segment = Region.Segment.NestedAfterData.Single(s => s.Name == name);
        var scope = Scope.CreateScope(this, segment, plan.ChildNavigatorType(segment)!);
        regions[name] = scope;
        return scope.Region.Navigator;
    }

    /// <summary>
    /// Detaches the region inside the page of an item, as the page does when it is unloaded.
    /// </summary>
    /// <param name="name">The name of the segment of the item.</param>
    public void DetachRegion(string name)
    {
        regions.Remove(name, out var scope);
        scope!.Region.IsDetached = true;
    }

    protected override bool TryClearContent()
    {
        if (!base.TryClearContent()) return false;

        Selected = string.Empty;
        return true;
    }

    protected override async ValueTask WaitForVisualTree(CancellationToken cancellationToken)
    {
        if (!Dispatcher.HasThreadAccess) throw new InvalidOperationException("The view is read off the thread of the user interface.");

        if (Region.Segment.NestedAfterData.FirstOrDefault(s => s.Name == Selected) is { } loaded
            && plan.Loading?.Invoke(loaded) is { } loading)
        {
            await loading.WaitAsync(cancellationToken);
        }

        if (!regions.ContainsKey(Selected)
            && Region.Segment.NestedAfterData.FirstOrDefault(s => s.Name == Selected) is { } segment
            && plan.ChildNavigatorType(segment) is not null
            && !plan.AttachesLate(segment))
        {
            var content = AttachRegion(Selected);
            if (KeptPage is { } page && segment.Nested.FirstOrDefault(nested => nested.Name == page) is { } kept)
                await content.NavigateAsync(new NameSegmentNavigationRequest(this, kept, Routing.Route.Empty.Add(kept)));
        }
    }
}

/// <summary>
/// A navigator of a dialog without a control: it is open from the time it navigates until it is closed. It attaches
/// the region that the view of the dialog would attach, before the navigation ends, as a dialog that has loaded does.
/// </summary>
internal sealed class FakeDialogNavigator : Navigator, IDialogNavigator
{
    private readonly FakeRegionPlan plan;

    public FakeDialogNavigator(IServiceProvider serviceProvider) : base(serviceProvider)
    {
        plan = serviceProvider.GetRequiredService<FakeRegionPlan>();
        plan.Alive.Add(this);
    }

    public bool IsOpen { get; private set; }

    public int CloseCount { get; private set; }

    /// <summary>
    /// Gets how many times the dialog was asked to close, also when it refused.
    /// </summary>
    public int AskedToCloseCount { get; private set; }

    /// <summary>
    /// Gets the view model of the view of the dialog, or <see langword="null"/> if the view has none.
    /// </summary>
    public object? ViewModel { get; private set; }

    protected override ValueTask<NavigationResult> NavigateCoreAsync(NavigationRequest request)
    {
        // The view model is created with the data of the route, as the real navigator does
        if (request.View?.ViewModel is not null) ViewModel = Scope.CreateViewModel(request, request.Route.Data).Result;
        IsOpen = true;
        return new(new NavigationResult(request, plan.DialogContent?.Invoke(request)));
    }

    protected override ValueTask WaitForVisualTree(CancellationToken cancellationToken)
    {
        if (!Dispatcher.HasThreadAccess) throw new InvalidOperationException("The view is read off the thread of the user interface.");

        if (plan.NeverLoads(Region.Segment)) throw new TimeoutException($"The view of '{Region.Segment.Name}' was not loaded.");

        if (plan.ChildNavigatorType(Region.Segment) is { } navigatorType)
        {
            Scope.CreateScope(this, Region.Segment, navigatorType);
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Gets or sets a value that makes the dialog refuse to close, as a handler of the closing of a content dialog can.
    /// </summary>
    public bool RefusesToClose { get; set; }

    /// <summary>
    /// Gets or sets a task that the closing of the dialog waits for, as that of a content dialog waits for the deferral of
    /// a handler.
    /// </summary>
    public Task? Closing { get; set; }

    public async Task<bool> CloseNavigator()
    {
        // As a content dialog, which is hidden through its control
        if (!Dispatcher.HasThreadAccess) throw new InvalidOperationException("The dialog is closed off the thread of the user interface.");
        AskedToCloseCount++;
        if (Closing is { } closing) await closing;
        if (RefusesToClose) return false;

        if (IsOpen) CloseCount++;
        IsOpen = false;
        Parent?.DetachDialog(this);

        return true;
    }

    /// <summary>Does what a dialog does when the user closes it with one of its own buttons.</summary>
    public void CloseByUser()
    {
        IsOpen = false;
        Parent?.DetachDialog(this);

        DialogHistory.OnClosedByUserAsync(this).AsTask().GetAwaiter().GetResult();
    }
}
