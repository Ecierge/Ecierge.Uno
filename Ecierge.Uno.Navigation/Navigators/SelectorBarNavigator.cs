namespace Ecierge.Uno.Navigation.Navigators;

using System;
using System.Collections.Immutable;
using System.Linq;

using Ecierge.Uno.Navigation;

using Microsoft.Extensions.Logging;

using RouteProperties = Ecierge.Uno.Navigation.Route;

/// <summary>
/// Navigates to the segment of the item that the user selects in a <see cref="SelectorBar"/>, and selects the item of
/// the segment that is navigated to.
/// </summary>
internal class SelectorBarNavigator : SelectorNavigator<SelectorBar>
{
    protected string navigatedName = string.Empty;
    protected SelectorBarItem? navigatedItem = null;

    protected override string SelectedName => navigatedName;

    public SelectorBarNavigator(IServiceProvider serviceProvider) : base(serviceProvider)
    {
        Target.SelectionChanged += OnSelectionChanged;
    }

    /// <inheritdoc/>
    internal override void OnRegionDetached() => Target.SelectionChanged -= OnSelectionChanged;

    /// <inheritdoc/>
    internal override void RestoreShown(ImmutableDictionary<string, ItemPage> pages)
    {
        base.RestoreShown(pages);
        // A bar that was loaded again keeps its selection, so the new navigator shows that item without navigating to it
        if (Target.SelectedItem is { } selectedItem && FindSegment(selectedItem) is { } segment)
            TryRestoreShown(segment, pages.GetValueOrDefault(segment.Name).Route);
    }

    /// <inheritdoc/>
    private protected override void OnShownRestored(NameSegment segment)
    {
        navigatedName = segment.Name;
        navigatedItem = Target.SelectedItem;
    }

    private async void OnSelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
     => await HandleEventAsync(nameof(SelectorBar.SelectionChanged), () => OpenSelectedItemAsync(sender));

    /// <summary>
    /// Navigates to the segment of the item that the user selected. When its page is not shown, for example because the
    /// rules deny it, the item of the page that is shown is selected again, so that the user can select the other one once
    /// more.
    /// </summary>
    private async Task OpenSelectedItemAsync(SelectorBar sender)
    {
        var selectedItem = Target.SelectedItem;
        if (selectedItem is null || selectedItem == navigatedItem) return;

        if (FindSegment(selectedItem) is not { } segment)
        {
            Logger.LogWarning("No segment found with name '{SegmentName}'", selectedItem.Text);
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

    /// <inheritdoc/>
    internal override bool KeepsContent(NavigationRequest request)
     => base.KeepsContent(request) && Target.SelectedItem == navigatedItem;

    /// <summary>
    /// Finds the segment of the item: the one that its segment name names, or else the one that its text names.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>The segment, or <see langword="null"/> if the region has none for the item.</returns>
    private NameSegment? FindSegment(SelectorBarItem item)
    {
        var segmentName = RouteProperties.GetSegmentName(item);
        return Region.Segment.NestedAfterData.FirstOrDefault(s => s.Name == segmentName)
            ?? Region.Segment.NestedAfterData.FirstOrDefault(s => s.Name == item.Text);
    }

    protected override NavigationResult SelectItem(NavigationRequest request)
    {
        if (KeepsContent(request)) return new NavigationResult(request, isSkipped: true);

        var selectorBar = Target;
        var item =
            selectorBar.Items.FirstOrDefault(
                i => RouteProperties.GetSegmentName(i) == request.NameSegment.Name
            );
        if (item is null)
        {
            item = selectorBar.Items.FirstOrDefault(i => i.Text == request.NameSegment.Name);
        }
        if (item is null)
        {
            Logger.LogWarning("No SelectorBarItem item found with Route.SegmentName or Name '{segmentName}'", request.NameSegment.Name);
            return new NavigationResult($"No SelectorBarItem item found with Route.SegmentName or Name '{request.NameSegment.Name}'");
        }
        navigatedName = request.NameSegment.Name;
        navigatedItem = item;
        // TODO: Rewrite to item selector and set index
        selectorBar.SelectedItem = item;
        return new NavigationResult(request);
    }

    protected override bool TryClearContent()
    {
        if (!base.TryClearContent()) return false;

        navigatedName = string.Empty;
        navigatedItem = null;
        Target.SelectedItem = null;
        return true;
    }
}
