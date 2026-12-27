namespace Ecierge.Uno.App.RuntimeTests;

using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;

using Ecierge.Uno.Controls;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Windows.System;

using global::Uno.UI.RuntimeTests;

/// <summary>
/// Where the focus is while <see cref="GroupedComboBox"/> is used: the box is one stop of the Tab key, the open drop-down has the focus on an item, and closing it gives the focus back to the box.
/// </summary>
[TestClass]
[RunsOnUIThread]
public sealed class GroupedComboBoxFocusTests
{
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Focusing_the_box_must_focus_its_text_box_or_the_box_itself(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);

        var isFocused = page.Box.Focus(FocusState.Programmatic);
        await UIHelper.WaitForIdle();

        Assert.IsTrue(isFocused);
        Assert.AreSame(page.FocusTarget, page.Focused);
        Assert.IsFalse(page.Box.IsDropDownOpen, "The focus opened the drop-down.");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Box_must_be_one_stop_of_the_Tab_key_in_both_directions(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        page.Before.Focus(FocusState.Keyboard);
        await UIHelper.WaitForIdle();

        await page.PressAsync(VirtualKey.Tab);
        Assert.AreSame(page.FocusTarget, page.Focused);

        await page.PressAsync(VirtualKey.Tab);
        Assert.AreSame(page.After, page.Focused, "The box has more than one stop.");

        await page.PressAsync(VirtualKey.Tab, VirtualKeyModifiers.Shift);
        Assert.AreSame(page.FocusTarget, page.Focused);

        await page.PressAsync(VirtualKey.Tab, VirtualKeyModifiers.Shift);
        Assert.AreSame(page.Before, page.Focused, "The box has more than one stop on the way back.");
    }

    [TestMethod]
    public async Task Switching_IsEditable_must_switch_the_part_that_takes_the_focus()
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true);

        page.Box.IsEditable = false;
        await UIHelper.WaitForIdle();
        page.Box.Focus(FocusState.Programmatic);
        await UIHelper.WaitForIdle();
        Assert.AreSame(page.Box, page.Focused);

        page.Box.IsEditable = true;
        await UIHelper.WaitForIdle();
        page.Box.Focus(FocusState.Programmatic);
        await UIHelper.WaitForIdle();
        Assert.AreSame(page.TextBox, page.Focused);
    }

    [TestMethod]
    public async Task Disabled_box_must_not_take_the_focus()
    {
        var page = await GroupedComboBoxPage.LoadAsync(configure: box => box.IsEnabled = false);

        page.Box.Focus(FocusState.Programmatic);
        await UIHelper.WaitForIdle();

        Assert.AreNotSame(page.Box, page.Focused);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Opening_a_box_without_a_selection_must_focus_the_first_item(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        await page.FocusBoxAsync();

        await page.SetDropDownOpenAsync(true);

        Assert.AreEqual(page.Floors[0], page.FocusedItem);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Opening_a_box_without_a_selection_must_focus_the_first_enabled_item(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        await page.DisableItemsAsync("N1");
        await page.FocusBoxAsync();

        await page.SetDropDownOpenAsync(true);

        Assert.IsFalse(page.ContainerOf(page.Floors[0]).IsEnabled, "The first item is not disabled.");
        Assert.AreEqual(page.Floors[1], page.FocusedItem);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Opening_the_box_must_focus_the_selected_item(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable, configure: box => box.SelectedIndex = 7);
        await page.FocusBoxAsync();

        await page.SetDropDownOpenAsync(true);
        Assert.AreEqual(page.Floors[7], page.FocusedItem);

        await page.SetDropDownOpenAsync(false);
        page.Box.SelectedIndex = 2;
        await page.SetDropDownOpenAsync(true);
        Assert.AreEqual(page.Floors[2], page.FocusedItem, "The second opening focused the item of the first one.");
    }

    [TestMethod]
    public async Task Opening_a_box_without_items_must_keep_the_focus_on_the_box()
    {
        var page = await GroupedComboBoxPage.LoadAsync(groups: []);
        await page.FocusBoxAsync();

        await page.SetDropDownOpenAsync(true);

        Assert.AreSame(page.Box, page.Focused);
        Assert.IsTrue(page.Box.IsDropDownOpen);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Closing_from_code_must_return_the_focus_to_the_box(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        await page.FocusBoxAsync();
        await page.SetDropDownOpenAsync(true);

        await page.SetDropDownOpenAsync(false);

        Assert.AreSame(page.FocusTarget, page.Focused);
    }

    [TestMethod]
    [DataRow(true, VirtualKey.Enter)]
    [DataRow(false, VirtualKey.Enter)]
    [DataRow(true, VirtualKey.Escape)]
    [DataRow(false, VirtualKey.Escape)]
    [DataRow(true, VirtualKey.F4)]
    [DataRow(false, VirtualKey.F4)]
    public async Task Closing_with_a_key_must_return_the_focus_to_the_box(bool isEditable, VirtualKey key)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        await page.OpenWithKeyboardAsync();

        await page.PressAsync(key);

        Assert.AreSame(page.FocusTarget, page.Focused);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Tab_must_leave_the_open_drop_down_for_the_next_control(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        await page.OpenWithKeyboardAsync();

        await page.PressAsync(VirtualKey.Tab);

        Assert.IsFalse(page.Box.IsDropDownOpen);
        Assert.AreSame(page.After, page.Focused);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Clicking_an_item_must_return_the_focus_to_the_box(bool isEditable)
    {
        var pointer = TestInput.RequirePointer();
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        await page.FocusBoxAsync();
        await page.SetDropDownOpenAsync(true);
        try
        {
            pointer.Tap(page.ContainerOf(page.Floors[1]));
            await UIHelper.WaitForIdle();

            Assert.AreSame(page.FocusTarget, page.Focused);
        }
        finally
        {
            pointer.CleanupPointers();
        }
    }

    /// <summary>
    /// A click outside the drop-down closes the popup first, which tells the box about it.
    /// </summary>
    [TestMethod]
    [DataRow(true, true)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(false, false)]
    public async Task Closing_must_focus_the_box_also_when_another_control_had_the_focus_before_the_opening(bool isEditable, bool isPopupFirst)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        page.Before.Focus(FocusState.Keyboard);
        await UIHelper.WaitForIdle();
        await page.SetDropDownOpenAsync(true);
        Assert.AreEqual(page.Floors[0], page.FocusedItem, "The open drop-down does not have the focus.");

        if (isPopupFirst) page.Popup.IsOpen = false;
        await page.SetDropDownOpenAsync(false);

        Assert.AreSame(page.FocusTarget, page.Focused);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Choosing_an_item_with_the_pointer_only_must_move_the_focus_from_another_control_to_the_box(bool isEditable)
    {
        var pointer = TestInput.RequirePointer();
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        page.Before.Focus(FocusState.Keyboard);
        await UIHelper.WaitForIdle();
        try
        {
            pointer.Tap(isEditable ? page.DropDownButton : page.Field);
            await UIHelper.WaitForIdle();
            Assert.IsTrue(page.Box.IsDropDownOpen, "The click did not open the drop-down.");
            pointer.CleanupPointers();

            pointer.Tap(page.ContainerOf(page.Floors[1]));
            await UIHelper.WaitForIdle();

            Assert.AreEqual(page.Floors[1], page.Box.SelectedItem);
            Assert.AreSame(page.FocusTarget, page.Focused);
        }
        finally
        {
            pointer.CleanupPointers();
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Opening_a_box_from_code_while_another_one_is_open_must_close_that_one_and_stay_open(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        var second = new GroupedComboBox { Width = 340, IsEditable = isEditable, ItemsSource = new[] { "One", "Two" } };
        page.Panel.Children.Add(second);
        await UIHelper.WaitForLoaded(second);
        await page.FocusBoxAsync();
        await page.SetDropDownOpenAsync(true);

        second.IsDropDownOpen = true;
        await UIHelper.WaitForIdle();

        Assert.IsFalse(page.Box.IsDropDownOpen, "Both drop-downs are open.");
        Assert.IsTrue(second.IsDropDownOpen, "The second drop-down closed again.");
        Assert.AreEqual("One", page.Focused is SelectorItem container ? second.ItemFromContainer(container) : null, "The second drop-down does not have the focus.");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Moving_the_focus_to_another_control_must_close_the_drop_down_and_leave_the_focus_there(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        await page.FocusBoxAsync();
        await page.SetDropDownOpenAsync(true);

        page.After.Focus(FocusState.Programmatic);
        await UIHelper.WaitForIdle();

        Assert.IsFalse(page.Box.IsDropDownOpen);
        Assert.AreSame(page.After, page.Focused);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Selecting_from_code_must_leave_the_focus_where_it_is(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        page.Before.Focus(FocusState.Programmatic);
        await UIHelper.WaitForIdle();

        page.Box.SelectedItem = page.Floors[0];
        await UIHelper.WaitForIdle();

        Assert.AreSame(page.Before, page.Focused);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Visual_state_must_show_the_focus_also_while_the_drop_down_has_it(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        Assert.AreEqual("Unfocused", FocusStateOf(page.Box));

        var line = UIHelper.GetChild<Rectangle>("FocusedLine", page.Box);

        // The text box of an editable box shows the focus itself
        await page.FocusBoxAsync();
        Assert.AreEqual(isEditable ? "FocusedEditable" : "FocusedNotEditable", FocusStateOf(page.Box));
        Assert.AreEqual(isEditable ? Visibility.Collapsed : Visibility.Visible, line.Visibility);

        await page.SetDropDownOpenAsync(true);
        Assert.AreEqual(isEditable ? "FocusedEditableDropDown" : "FocusedNotEditable", FocusStateOf(page.Box), "The box looks unfocused while its drop-down has the focus.");
        Assert.AreEqual(Visibility.Visible, line.Visibility, "Nothing shows the focus of the field while the drop-down has it.");

        page.After.Focus(FocusState.Programmatic);
        await UIHelper.WaitForIdle();
        Assert.AreEqual("Unfocused", FocusStateOf(page.Box));
        Assert.AreEqual(Visibility.Collapsed, line.Visibility);
    }

    [TestMethod]
    public async Task Switching_IsEditable_of_an_open_box_must_switch_its_visual_state()
    {
        var page = await GroupedComboBoxPage.LoadAsync();
        await page.SetDropDownOpenAsync(true);
        Assert.AreEqual("FocusedNotEditable", FocusStateOf(page.Box));

        page.Box.IsEditable = true;

        Assert.AreEqual("FocusedEditableDropDown", FocusStateOf(page.Box));
    }

    [TestMethod]
    public async Task Item_that_is_no_tab_stop_must_be_skipped()
    {
        GroupedComboBoxItem[] items = [new() { Content = "One", IsTabStop = false }, new() { Content = "Two" }, new() { Content = "Three" }];
        var page = await GroupedComboBoxPage.LoadAsync(configure: box => box.ItemsSource = items);
        await page.FocusBoxAsync();

        await page.SetDropDownOpenAsync(true);

        Assert.AreSame(items[1], page.FocusedItem);
    }

    [TestMethod]
    public async Task Change_of_a_group_must_keep_the_focus_on_an_item_that_is_its_own_container()
    {
        ObservableCollection<GroupedComboBoxItem> rows = [new() { Content = "One" }, new() { Content = "Two" }];
        ObservableCollection<ObservableCollection<GroupedComboBoxItem>> groups = [rows];
        var page = await GroupedComboBoxPage.LoadAsync(configure: box => box.ItemsSource = new CollectionViewSource { IsSourceGrouped = true, Source = groups }.View);
        await page.OpenWithKeyboardAsync();
        var second = rows[1];
        second.Focus(FocusState.Keyboard);
        await UIHelper.WaitForIdle();
        Assert.AreSame(second, page.Focused, "The item did not take the focus.");

        rows.Add(new() { Content = "Three" });
        await UIHelper.WaitForIdle();

        Assert.AreSame(second, page.Focused);
    }

    [TestMethod]
    public async Task Change_of_a_group_must_keep_the_focus_on_the_focused_item()
    {
        var page = await GroupedComboBoxPage.LoadAsync();
        await page.OpenWithKeyboardAsync();
        await page.FocusItemAsync(page.Floors[2]);

        page.Groups[0].Add(new Floor("North", "N6"));
        await UIHelper.WaitForIdle();

        Assert.AreEqual(page.Floors[2], page.FocusedItem);
        Assert.AreEqual(FocusState.Keyboard, ((Control)page.Focused!).FocusState);
    }

    [TestMethod]
    public async Task Change_of_a_later_group_must_keep_the_focus_on_the_focused_item()
    {
        var page = await GroupedComboBoxPage.LoadAsync();
        await page.SetDropDownOpenAsync(true);
        var focused = page.Floors[5];
        await page.FocusItemAsync(focused);

        page.Groups[2].Add(new Floor("South", "S5"));
        await UIHelper.WaitForIdle();

        Assert.AreEqual(focused, page.FocusedItem);
    }

    /// <summary>
    /// An item is removed from a later group, from an earlier one and from an earlier one that has no other item.
    /// </summary>
    [TestMethod]
    [DataRow(1, 2, 1)]
    [DataRow(5, 0, 0)]
    [DataRow(7, 1, 0)]
    public async Task Removing_an_item_of_another_group_must_keep_the_focus_on_the_focused_item(int focusedIndex, int changedGroup, int removedIndex)
    {
        var page = await GroupedComboBoxPage.LoadAsync();
        await page.SetDropDownOpenAsync(true);
        var focused = page.Floors[focusedIndex];
        await page.FocusItemAsync(focused);

        page.Groups[changedGroup].RemoveAt(removedIndex);
        await UIHelper.WaitForIdle();

        Assert.AreEqual(focused, page.FocusedItem);
    }

    [TestMethod]
    public async Task Change_of_a_group_must_keep_the_focus_on_the_second_of_two_equal_items()
    {
        var page = await GroupedComboBoxPage.LoadAsync(groups: [new FloorGroup("North", "N1", "N1", "N2")]);
        var second = page.Floors[1];
        await page.OpenWithKeyboardAsync();
        ((Control)page.Box.ContainerFromIndex(1)).Focus(FocusState.Keyboard);
        await UIHelper.WaitForIdle();

        page.Groups[0].Add(new Floor("North", "N3"));
        await UIHelper.WaitForIdle();
        Assert.AreEqual(1, page.Box.IndexFromContainer((DependencyObject)page.Focused!));
        await page.PressAsync(VirtualKey.Enter);

        Assert.AreSame(second, page.Box.SelectedItem);
    }

    private static string? FocusStateOf(GroupedComboBox box) =>
        VisualStateManager.GetVisualStateGroups((FrameworkElement)VisualTreeHelper.GetChild(box, 0)).Single(group => group.Name == "FocusStates").CurrentState?.Name;
}
