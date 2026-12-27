namespace Ecierge.Uno.Navigation.Navigators;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

using Ecierge.Uno.Navigation;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;

using RouteProperties = Ecierge.Uno.Navigation.Route;

/// <summary>
/// Selects the item of a <see cref="NavigationView"/> whose route segment name is the name of the segment.
/// </summary>
public class ByNameNavigationViewItemSelector : ItemSelector<NavigationView>
{
    /// <inheritdoc/>
    public override NavigationResult SelectItem(NavigationView target, Navigator navigator, NavigationRequest request)
    {
        // TODO: Make lazy
        List<NavigationViewItem> allContainers = new();
        void AddItems(object item)
        {
            if (target.ContainerFromMenuItem(item) is not NavigationViewItem container) return;
            allContainers.Add(container);
            foreach (var childItem in container.MenuItems)
            {
                AddItems(childItem);
            }
        }

        foreach (object menuItem in target.MenuItems)
        {
            AddItems(menuItem);
        }
        foreach (object footerMenuItem in target.FooterMenuItems)
        {
            AddItems(footerMenuItem);
        }

        NameSegment segment = request.NameSegment;
        var segmentName = segment.Name;
        var containerToSelect = allContainers.FirstOrDefault(c => RouteProperties.GetSegmentName(c) == segmentName);
        if (containerToSelect != default)
        {
            var itemToSelect = target.MenuItemFromContainer(containerToSelect);
            target.SelectedItem = itemToSelect;
            return new NavigationResult(request);
        }
        else
        {
            target.SelectedItem = null;
            GetLogger(navigator).LogWarning("No NavigationViewItem item found with name or text '{segmentName}'", segmentName);
            return new NavigationResult($"No NavigationViewItem item found with name or text '{segmentName}'");
        }
    }
}

/// <summary>
/// Connects the back button of a <see cref="NavigationView"/> with the history of the window.
/// </summary>
internal static class NavigationViewBackButton
{
    /// <summary>
    /// The connection of every view. A view gets another navigator when its region is attached again, and the button
    /// of a view that kept the connection of the old one would go back twice for one click.
    /// </summary>
    private static readonly ConditionalWeakTable<NavigationView, Connection> Connections = new();

    /// <summary>
    /// The button goes back in the history of the window and is enabled while there is a page to go back to. The
    /// connection that the view had before is removed.
    /// </summary>
    /// <param name="navigator">The navigator of the region of the view.</param>
    /// <param name="target">The view.</param>
    public static void Attach(Navigator navigator, NavigationView target)
    {
        Detach(target);
        Connections.Add(target, new Connection(navigator, target));
    }

    /// <summary>
    /// Removes the connection of the view, whose region is detached.
    /// </summary>
    /// <param name="target">The view.</param>
    public static void Detach(NavigationView target)
    {
        if (!Connections.TryGetValue(target, out var connection)) return;

        Connections.Remove(target);
        connection.Dispose();
    }

    /// <summary>
    /// The handler of the button and what keeps the button enabled.
    /// </summary>
    private sealed class Connection : IDisposable
    {
        private readonly Navigator navigator;
        private readonly NavigationView target;
        private readonly JournalTracking tracking;
        private bool isDisposed;

        /// <summary>
        /// Connects the view.
        /// </summary>
        /// <param name="navigator">The navigator of the region of the view.</param>
        /// <param name="target">The view.</param>
        public Connection(Navigator navigator, NavigationView target)
        {
            this.navigator = navigator;
            this.target = target;
            target.BackRequested += OnBackRequested;
            // The journal lives as long as the window, and the view only as long as its shell, so the journal holds the
            // connection, which keeps the view, only weakly
            tracking = JournalTracking.WhileAlive(navigator.Journal, this, static connection => connection.Follow());
        }

        /// <summary>
        /// Removes the handler and stops following the history.
        /// </summary>
        public void Dispose()
        {
            if (isDisposed) return;

            isDisposed = true;
            target.BackRequested -= OnBackRequested;
            tracking.Dispose();
        }

        /// <summary>
        /// Follows a change of the history on the thread of the view.
        /// </summary>
        private void Follow()
        {
            var dispatcher = navigator.Dispatcher;
            if (dispatcher.HasThreadAccess) UpdateButton();
            else dispatcher.TryEnqueue(DispatcherQueuePriority.Normal, UpdateButton);
        }

        private void UpdateButton()
        {
            if (!isDisposed) target.IsBackEnabled = navigator.Journal.CanGoBack;
        }

        private async void OnBackRequested(NavigationView sender, NavigationViewBackRequestedEventArgs args)
         => await navigator.HandleEventAsync(nameof(NavigationView.BackRequested), async () =>
            {
                if (navigator.Journal.CanGoBack) await navigator.GoBackAsync(sender);
            });
    }
}

/// <summary>
/// Navigates to the segment of the item that the user selects in a <see cref="NavigationView"/>, and selects the
/// item of the segment that is navigated to.
/// </summary>
public class NavigationViewNavigator : SelectorNavigator<NavigationView>
{
    /// <summary>
    /// Name of the segment that was navigated to.
    /// </summary>
    protected string navigatedName = string.Empty;

    /// <summary>
    /// Item that was navigated to. Used to prevent navigation on an item that is already selected.
    /// </summary>
    protected object? navigatedItem = null;

    /// <inheritdoc/>
    protected override string SelectedName => navigatedName;

    private readonly ItemSelector<NavigationView> itemSelector;

    /// <summary>
    /// Set while a navigation selects the item of its segment, which the view announces like a selection of the user.
    /// </summary>
    private bool isSelecting;

    /// <summary>
    /// Creates a navigator.
    /// </summary>
    /// <param name="serviceProvider">The services of the scope of the region.</param>
    /// <exception cref="InvalidOperationException">
    /// The control of the region is not a <see cref="NavigationView"/>, or its item selector is not registered.
    /// </exception>
    public NavigationViewNavigator(IServiceProvider serviceProvider) : base(serviceProvider)
    {
        Type itemSelectorType = NavigationRegion.GetItemSelectorType(Target) ?? typeof(ByNameNavigationViewItemSelector);
        itemSelector = (ItemSelector<NavigationView>)ServiceProvider.GetRequiredService(itemSelectorType);
        NavigationViewBackButton.Attach(this, Target);
        Target.SelectionChanged += OnSelectionChanged;
    }

    /// <inheritdoc/>
    internal override void OnRegionDetached() => Target.SelectionChanged -= OnSelectionChanged;

    /// <inheritdoc/>
    internal override void RestoreShown(ImmutableDictionary<string, ItemPage> pages)
    {
        base.RestoreShown(pages);
        // A view that was loaded again can keep its selection, so the new navigator shows that item without navigating to it
        if (Target.SelectedItem is { } selectedItem && FindSegmentOfItem(selectedItem) is { } segment)
            TryRestoreShown(segment, pages.GetValueOrDefault(segment.Name).Route);
    }

    /// <inheritdoc/>
    private protected override void OnShownRestored(NameSegment segment)
    {
        navigatedName = segment.Name;
        navigatedItem = Target.SelectedItem;
    }

    private async void OnSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
     => await HandleEventAsync(nameof(NavigationView.SelectionChanged), () => OpenSelectedItemAsync(sender));

    /// <summary>
    /// Navigates to the segment of the item that the user selected. When its page is not shown, for example because the
    /// rules deny it, the item of the page that is shown is selected again, so that the user can select the other one once
    /// more.
    /// </summary>
    private async Task OpenSelectedItemAsync(NavigationView sender)
    {
        // A selection that a navigation makes is shown by that navigation, so it must not start another one
        if (isSelecting) return;

        var selectedItem = Target.SelectedItem;
        if (selectedItem is null || selectedItem == navigatedItem) return;
        if (GetSegmentName(selectedItem) is not { } segmentName) return;

        var segment = FindSegment(segmentName);
        if (segment is null)
        {
            Logger.LogWarning("No segment found with name '{SegmentName}'", segmentName);
            return;
        }

        try
        {
            // The selection is announced and recorded like any other navigation
            await this.NavigateSelectedAsync(sender, segment);
        }
        finally
        {
            // What the user or another navigation has selected meanwhile stays
            if (navigatedItem != selectedItem && Target.SelectedItem == selectedItem) Target.SelectedItem = navigatedItem;
        }
    }

    /// <summary>
    /// Gets the name that the container of the item gives to its segment.
    /// </summary>
    /// <param name="item">The item of the view.</param>
    /// <returns>The name, or <see langword="null"/> if the item has no container or its container names no segment.</returns>
    private string? GetSegmentName(object item)
     => Target.ContainerFromMenuItem(item) is NavigationViewItem container ? RouteProperties.GetSegmentName(container) : null;

    private NameSegment? FindSegment(string segmentName) => Region.Segment.NestedAfterData.FirstOrDefault(s => s.Name == segmentName);

    private NameSegment? FindSegmentOfItem(object item) => GetSegmentName(item) is { } segmentName ? FindSegment(segmentName) : null;

    /// <inheritdoc/>
    internal override bool KeepsContent(NavigationRequest request)
     => base.KeepsContent(request) && Target.SelectedItem == navigatedItem;

    /// <inheritdoc/>
    protected override NavigationResult SelectItem(NavigationRequest request)
    {
        // The item of the segment is selected already, so the region keeps what is shown below it
        if (KeepsContent(request)) return new NavigationResult(request, isSkipped: true);

        NavigationResult result;
        var shownPage = ShownPage;
        var wasSelecting = isSelecting;
        isSelecting = true;
        try
        {
            result = itemSelector.SelectItem(Target, this, request);
        }
        finally
        {
            isSelecting = wasSelecting;
        }

        // A navigation that a handler of the selection started has selected its own item by now
        if (!result.Success || ShownPage != shownPage) return result;
        navigatedItem = Target.SelectedItem;
        navigatedName = request.NameSegment.Name;
        return result;
    }

    /// <inheritdoc/>
    protected override bool TryClearContent()
    {
        if (!base.TryClearContent()) return false;

        navigatedName = string.Empty;
        navigatedItem = null;
        Target.SelectedItem = null;
        return true;
    }
}

/// <summary>
/// Shows the view of the segment in the content of a <see cref="NavigationView"/>, and selects the item of the
/// segment after the navigation has finished.
/// </summary>
public class NavigationViewContentNavigator : ContentControlNavigatorBase<NavigationView>
{
    /// <summary>
    /// Name of the segment that was navigated to.
    /// </summary>
    protected string navigatedName = string.Empty;

    /// <summary>
    /// Item that was navigated to.
    /// </summary>
    protected object? navigatedItem = null;

    /// <summary>
    /// Gets the name of the segment that was navigated to.
    /// </summary>
    protected string SelectedName => navigatedName;

    private readonly ItemSelector<NavigationView> itemSelector;

    /// <summary>
    /// Creates a navigator.
    /// </summary>
    /// <param name="serviceProvider">The services of the scope of the region.</param>
    /// <exception cref="InvalidOperationException">
    /// The control of the region is not a <see cref="NavigationView"/>, or its item selector is not registered.
    /// </exception>
    public NavigationViewContentNavigator(IServiceProvider serviceProvider) : base(serviceProvider)
    {
        Type itemSelectorType = NavigationRegion.GetItemSelectorType(Target) ?? typeof(ByNameNavigationViewItemSelector);
        itemSelector = (ItemSelector<NavigationView>)ServiceProvider.GetRequiredService(itemSelectorType);
        NavigationViewBackButton.Attach(this, Target);
    }

    /// <inheritdoc/>
    protected override bool TryClearContent()
    {
        navigatedName = string.Empty;
        navigatedItem = null;
        Target.SelectedItem = null;
        return base.TryClearContent();
    }

    /// <inheritdoc/>
    internal override bool KeepsContent(NavigationRequest request) => navigatedName == request.NameSegment.Name;

    /// <inheritdoc/>
    internal override ImmutableDictionary<string, ItemPage> ItemPages
     => navigatedName.Length > 0 ? base.ItemPages.Add(navigatedName, new(Route, ShownPage)) : base.ItemPages;

    /// <inheritdoc/>
    internal override void RestoreShown(ImmutableDictionary<string, ItemPage> pages)
    {
        // A view that was loaded again keeps its selection and its content, so the new navigator shows that item without
        // navigating to it
        if (Target.SelectedItem is { } selectedItem
            && Target.ContainerFromMenuItem(selectedItem) is NavigationViewItem container
            && RouteProperties.GetSegmentName(container) is { } segmentName
            && Region.Segment.NestedAfterData.FirstOrDefault(s => s.Name == segmentName) is { } segment)
            TryRestoreShown(segment, pages.GetValueOrDefault(segment.Name).Route);
    }

    /// <inheritdoc/>
    private protected override void OnShownRestored(NameSegment segment)
    {
        // Without a content the view of the segment is still to be created
        if (Target.Content is null) return;

        navigatedName = segment.Name;
        navigatedItem = Target.SelectedItem;
    }

#pragma warning disable CS1998 // Async method lacks 'await' operators and will run synchronously
    /// <inheritdoc/>
    protected override async ValueTask<NavigationResult> NavigateCoreAsync(NavigationRequest request)
    {
        if (KeepsContent(request)) return new NavigationResult(request, isSkipped: true);

        var result = CreateView(request);
        if (!result.Success) return result;

        navigatedName = request.NameSegment.Name;
        navigatedItem = Target.SelectedItem;
        var view = result.Result;
        ReplaceView((FrameworkElement?)view);

        var navigationStatus = NavigationStatus;
        void NavigationFinished(object? sender, NavigationResponse e)
        {
            navigationStatus.NavigationFinished -= NavigationFinished;

            // Any navigation of the window can be the one that ends, also after a newer page has replaced the view, or it was
            // taken out because it was not loaded in time: the item of a page that is not shown is not selected
            if (ReferenceEquals(Target.Content, view)) itemSelector.SelectItem(Target, this, request);
        }
        navigationStatus.NavigationFinished += NavigationFinished;

        return new NavigationResult(request, view);
    }
#pragma warning restore CS1998 // Async method lacks 'await' operators and will run synchronously
}
