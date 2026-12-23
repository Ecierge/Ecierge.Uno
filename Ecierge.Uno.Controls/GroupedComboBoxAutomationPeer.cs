namespace Ecierge.Uno.Controls;

using Microsoft.UI.Xaml.Automation.Peers;

/// <summary>
/// The box takes the focus itself while it is not editable, so without a name of the app it is named after its header.
/// </summary>
/// <param name="owner">The box.</param>
internal sealed partial class GroupedComboBoxAutomationPeer(GroupedComboBox owner) : ListViewBaseAutomationPeer(owner)
{
    protected override string GetNameCore()
    {
        var name = base.GetNameCore();
        return string.IsNullOrEmpty(name) ? owner.HeaderText : name;
    }
}
