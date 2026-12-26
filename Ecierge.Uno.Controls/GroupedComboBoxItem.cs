namespace Ecierge.Uno.Controls;

/// <summary>
/// The container of an item in the drop-down of a <see cref="GroupedComboBox"/>.
/// </summary>
public partial class GroupedComboBoxItem : ListViewItem
{
    public GroupedComboBoxItem()
    {
        Initialize();

        DefaultStyleKey = typeof(GroupedComboBoxItem);
        IsGeneratedContainer = true;
    }

    partial void Initialize();

    protected bool IsGeneratedContainer { get; }

#if HAS_UNO
    /// <summary>
    /// Whether the container only shows the selection of its box, so that it has nothing to report.
    /// </summary>
    private bool isShowingSelection;

    /// <summary>
    /// Shows whether the box has the item selected, without a report to the box.
    /// </summary>
    internal void ShowSelection(bool isSelected)
    {
        isShowingSelection = true;
        IsSelected = isSelected;
        isShowingSelection = false;
    }

    /// <inheritdoc/>
    protected override void OnIsSelectedChanged(bool oldIsSelected, bool newIsSelected)
    {
        if (!isShowingSelection) base.OnIsSelectedChanged(oldIsSelected, newIsSelected);
    }
#endif
}
