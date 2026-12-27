namespace Ecierge.Uno.Navigation;

using Ecierge.Uno.Navigation.Navigators;

/// <summary>
/// Tells a navigation that waits for something in a region that what it goes on from may have changed: a page was shown in
/// the region or in one around it, one of them was emptied, or a dialog over one of them was opened or closed. It is told
/// after the change, when the routes and the children of the regions are those of the new page.
/// </summary>
internal sealed class RegionChanges : IDisposable
{
    private readonly List<Navigator> regions = new();
    private readonly HashSet<Navigator> dialogs = new(ReferenceEqualityComparer.Instance);
    private readonly Action changed;

    /// <summary>
    /// Starts to listen.
    /// </summary>
    /// <param name="region">The navigator of the region.</param>
    /// <param name="changed">Runs after every change.</param>
    public RegionChanges(Navigator region, Action changed)
    {
        this.changed = changed;
        for (Navigator? current = region; current is not null; current = current.Parent)
        {
            regions.Add(current);
            current.ShownPageChanged += OnShownPageChanged;
            current.ChildNavigatorChanged += OnChildNavigatorChanged;
            Follow(current.ChildNavigator);
        }
    }

    private void OnShownPageChanged(object? sender, EventArgs args) => changed();

    // The children change in the middle of a navigation too, so only a dialog is followed from here: it tells when it is
    // shown, and when it is closed again
    private void OnChildNavigatorChanged(object? sender, NavigatorChangedEventArgs args) => Follow(args.NewNavigator);

    private void Follow(Navigator? child)
    {
        if (child is not IDialogNavigator) return;

        lock (dialogs)
        {
            // The regions around can have the dialog among them already
            if (!regions.Contains(child) && dialogs.Add(child)) child.ShownPageChanged += OnShownPageChanged;
        }
    }

    /// <summary>
    /// Stops listening.
    /// </summary>
    public void Dispose()
    {
        foreach (var region in regions)
        {
            region.ShownPageChanged -= OnShownPageChanged;
            region.ChildNavigatorChanged -= OnChildNavigatorChanged;
        }

        lock (dialogs)
        {
            foreach (var dialog in dialogs) dialog.ShownPageChanged -= OnShownPageChanged;
            dialogs.Clear();
        }
    }
}
