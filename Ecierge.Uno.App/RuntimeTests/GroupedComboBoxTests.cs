namespace Ecierge.Uno.App.RuntimeTests;

using System;
using System.Threading.Tasks;

using Ecierge.Uno.Controls;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using global::Uno.UI.RuntimeTests;

/// <summary>
/// The <see cref="GroupedComboBox"/> in a live tree: what it listens to while it is in the window.
/// </summary>
[TestClass]
[RunsOnUIThread]
public sealed class GroupedComboBoxTests
{
    // WinUI raises Loaded for an element that is moved at once before its late Unloaded; Uno raises Unloaded first
    [TestMethod]
    public async Task A_grouped_combo_box_that_is_put_back_at_once_must_still_close_its_drop_down_when_the_focus_moves()
    {
        var box = CreateBox();
        var button = new Button();
        var panel = new StackPanel { Children = { box, button } };
        await UIHelper.Load(panel);

        panel.Children.Remove(box);
        panel.Children.Insert(0, box);
        await Task.Delay(200);
        await UIHelper.WaitForIdle();
        box.IsDropDownOpen = true;
        await UIHelper.WaitForIdle();
        var isFocused = button.Focus(FocusState.Programmatic);
        await UIHelper.WaitForIdle();

        Assert.IsTrue(box.IsLoaded, "Expected the control to be in the tree.");
        Assert.IsTrue(isFocused, "Expected the button to take the focus.");
        Assert.IsFalse(box.IsDropDownOpen, "Expected the drop-down to close when the focus moves to another control.");
    }

    // The default template takes brushes of the theme that do not resolve with the palette of the sample on Windows, so
    // the control gets a template with the parts that it needs and nothing of the theme
    private static GroupedComboBox CreateBox()
     => new()
     {
         Template = (ControlTemplate)XamlReader.Load(
             """
             <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                              xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                              xmlns:controls="using:Ecierge.Uno.Controls"
                              TargetType="controls:GroupedComboBox">
               <Grid x:Name="MainGrid">
                 <ContentPresenter x:Name="ContentPresenter" />
                 <TextBox x:Name="EditableText" />
                 <Popup x:Name="Popup" />
               </Grid>
             </ControlTemplate>
             """
         )
     };
}
