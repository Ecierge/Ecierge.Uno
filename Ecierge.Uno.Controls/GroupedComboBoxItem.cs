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
}
