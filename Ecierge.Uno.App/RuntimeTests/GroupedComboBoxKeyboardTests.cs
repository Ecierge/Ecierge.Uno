namespace Ecierge.Uno.App.RuntimeTests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Ecierge.Uno.Controls;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Windows.Foundation;
using Windows.System;

using global::Uno.UI.RuntimeTests;

/// <summary>
/// The keys of <see cref="GroupedComboBox"/>: what they do while the drop-down is closed, and how they move through the columns and the groups of the open one.
/// </summary>
/// <remarks>
/// Inside the open drop-down the keys move the focus, and the selection follows only when Enter or Tab, or Space in a box that is not editable, accepts the focused item, like the drop-down of a <see cref="ComboBox"/> with <see cref="ComboBoxSelectionChangedTrigger.Committed"/>.
/// The keyboard comes from <see cref="TestInput"/>, so the Windows head reports these tests inconclusive.
/// </remarks>
[TestClass]
[RunsOnUIThread]
public sealed class GroupedComboBoxKeyboardTests
{
    [TestMethod]
    [DataRow(true, VirtualKey.F4, VirtualKeyModifiers.None)]
    [DataRow(false, VirtualKey.F4, VirtualKeyModifiers.None)]
    [DataRow(true, VirtualKey.Down, VirtualKeyModifiers.Menu)]
    [DataRow(false, VirtualKey.Down, VirtualKeyModifiers.Menu)]
    [DataRow(true, VirtualKey.Up, VirtualKeyModifiers.Menu)]
    [DataRow(false, VirtualKey.Up, VirtualKeyModifiers.Menu)]
    public async Task Toggle_key_must_open_and_close_the_drop_down_without_selecting(bool isEditable, VirtualKey key, VirtualKeyModifiers modifiers)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        await page.FocusBoxAsync();

        await page.PressAsync(key, modifiers);
        Assert.IsTrue(page.Box.IsDropDownOpen);

        await page.PressAsync(key, modifiers);
        Assert.IsFalse(page.Box.IsDropDownOpen);
        Assert.IsNull(page.Box.SelectedItem);
    }

    [TestMethod]
    [DataRow(VirtualKey.Enter)]
    [DataRow(VirtualKey.Space)]
    public async Task Enter_and_Space_must_open_a_box_that_is_not_editable(VirtualKey key)
    {
        var page = await GroupedComboBoxPage.LoadAsync();
        await page.FocusBoxAsync();

        await page.PressAsync(key);

        Assert.IsTrue(page.Box.IsDropDownOpen);
        Assert.IsNull(page.Box.SelectedItem, "The key that opened the drop-down accepted an item too.");
    }

    [TestMethod]
    public async Task Enter_must_leave_a_closed_editable_box_closed()
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true);
        await page.FocusBoxAsync();

        await page.PressAsync(VirtualKey.Enter);

        Assert.IsFalse(page.Box.IsDropDownOpen);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Up_and_Down_must_step_through_the_items_of_a_closed_box_across_the_groups(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        await page.FocusBoxAsync();

        var down = new List<object?>();
        foreach (var _ in page.Floors)
        {
            await page.PressAsync(VirtualKey.Down);
            down.Add(page.Box.SelectedItem);
        }

        Assert.AreSequenceEqual(page.Floors, down);
        Assert.AreEqual("S4", page.DisplayedText());

        await page.PressAsync(VirtualKey.Down);
        Assert.AreEqual(page.Floors[^1], page.Box.SelectedItem, "Down on the last item wrapped around.");

        await page.PressAsync(VirtualKey.Up);
        Assert.AreEqual(page.Floors[^2], page.Box.SelectedItem);
        Assert.IsFalse(page.Box.IsDropDownOpen, "The arrows opened the drop-down.");
    }

    [TestMethod]
    public async Task Up_must_stay_on_the_first_item_of_a_closed_box()
    {
        var page = await GroupedComboBoxPage.LoadAsync(configure: box => box.SelectedIndex = 0);
        await page.FocusBoxAsync();

        await page.PressAsync(VirtualKey.Up);

        Assert.AreEqual(page.Floors[0], page.Box.SelectedItem);
    }

    [TestMethod]
    public async Task Home_and_End_must_select_the_first_and_the_last_item_of_a_closed_box_that_is_not_editable()
    {
        var page = await GroupedComboBoxPage.LoadAsync();
        await page.FocusBoxAsync();

        await page.PressAsync(VirtualKey.End);
        Assert.AreEqual(page.Floors[^1], page.Box.SelectedItem);

        await page.PressAsync(VirtualKey.Home);
        Assert.AreEqual(page.Floors[0], page.Box.SelectedItem);
    }

    [TestMethod]
    public async Task Left_Right_Home_and_End_must_move_the_caret_of_a_closed_editable_box()
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true, configure: box => box.SelectedIndex = 1);
        await page.FocusBoxAsync();

        await page.PressAsync(VirtualKey.Home);
        await page.PressAsync(VirtualKey.Right);
        Assert.AreEqual(1, page.TextBox.SelectionStart);

        await page.PressAsync(VirtualKey.Left);
        Assert.AreEqual(0, page.TextBox.SelectionStart);

        await page.PressAsync(VirtualKey.End);
        Assert.AreEqual(2, page.TextBox.SelectionStart);
        Assert.AreEqual(page.Floors[1], page.Box.SelectedItem, "The caret keys changed the selection.");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Escape_must_pass_a_closed_box_by(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        var reached = CollectUnhandledKeys(page);
        await page.FocusBoxAsync();

        await page.PressAsync(VirtualKey.Escape);

        Assert.AreEqual(VirtualKey.Escape, Assert.ContainsSingle(reached));
    }

    [TestMethod]
    public async Task Drop_down_of_the_tests_must_have_uneven_columns()
    {
        var page = await GroupedComboBoxPage.LoadAsync();
        await page.SetDropDownOpenAsync(true);

        var columns = page.Columns();

        Assert.IsGreaterThan(1, columns.Count, "The drop-down has one column, so the tests of Left and Right check nothing.");
        Assert.IsGreaterThan(1, columns.Select(column => column.Count).Distinct().Count(), "Every column has the same length, so the tests do not check the end of a shorter one.");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Down_and_Up_must_walk_a_column_of_the_drop_down_item_by_item(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        await page.OpenWithKeyboardAsync();
        var column = page.Columns()[0];
        await page.FocusItemAsync(column[0]);

        var down = await WalkAsync(page, VirtualKey.Down, column.Count - 1);
        Assert.AreSequenceEqual(column.Skip(1), down);

        var up = await WalkAsync(page, VirtualKey.Up, column.Count - 1);
        Assert.AreSequenceEqual(column.Reverse().Skip(1), up);
        Assert.IsNull(page.Box.SelectedItem, "Moving the focus selected an item.");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Right_and_Left_must_go_to_the_nearest_item_of_the_neighbor_column(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        await page.OpenWithKeyboardAsync();
        var columns = page.Columns();

        foreach (var floor in columns[0])
        {
            await page.FocusItemAsync(floor);
            await page.PressAsync(VirtualKey.Right);

            AssertNearest(page, floor, columns[1]);
        }

        foreach (var floor in columns[1])
        {
            await page.FocusItemAsync(floor);
            await page.PressAsync(VirtualKey.Left);

            AssertNearest(page, floor, columns[0]);
        }
    }

    [TestMethod]
    public async Task Arrows_must_stop_at_the_edges_of_the_drop_down()
    {
        var page = await GroupedComboBoxPage.LoadAsync();
        await page.OpenWithKeyboardAsync();
        var columns = page.Columns();
        var first = columns[0][0];
        var last = columns[^1][0];

        await page.FocusItemAsync(first);
        await page.PressAsync(VirtualKey.Up);
        Assert.AreEqual(first, page.FocusedItem, "Up left the first item.");
        await page.PressAsync(VirtualKey.Left);
        Assert.AreEqual(first, page.FocusedItem, "Left left the first column.");

        await page.FocusItemAsync(last);
        await page.PressAsync(VirtualKey.Right);
        Assert.AreEqual(last, page.FocusedItem, "Right left the last column.");

        var lowest = page.Floors.MaxBy(floor => page.BoundsOf(floor).Bottom)!;
        await page.FocusItemAsync(lowest);
        await page.PressAsync(VirtualKey.Down);
        Assert.AreEqual(lowest, page.FocusedItem, "Down left the lowest item.");
        Assert.IsTrue(page.Box.IsDropDownOpen);
    }

    [TestMethod]
    public async Task Down_must_stop_at_the_end_of_a_shorter_column()
    {
        var page = await GroupedComboBoxPage.LoadAsync();
        await page.OpenWithKeyboardAsync();
        var last = page.Columns().MinBy(column => column.Count)![^1];
        await page.FocusItemAsync(last);

        await page.PressAsync(VirtualKey.Down);

        Assert.AreEqual(last, page.FocusedItem, "Down went to another column.");
    }
    [TestMethod]
    public async Task Home_and_End_must_go_to_the_first_and_the_last_item_of_the_drop_down()
    {
        var page = await GroupedComboBoxPage.LoadAsync();
        await page.OpenWithKeyboardAsync();

        await page.PressAsync(VirtualKey.End);
        Assert.AreEqual(page.Floors[^1], page.FocusedItem);

        await page.PressAsync(VirtualKey.Home);
        Assert.AreEqual(page.Floors[0], page.FocusedItem);
    }

    [TestMethod]
    public async Task Home_and_End_must_skip_the_disabled_items_at_the_edges_of_the_drop_down()
    {
        var page = await GroupedComboBoxPage.LoadAsync();
        await page.DisableItemsAsync("N1", "S4");
        await page.OpenWithKeyboardAsync();

        await page.PressAsync(VirtualKey.End);
        Assert.AreEqual(page.Floors[^2], page.FocusedItem);

        await page.PressAsync(VirtualKey.Home);
        Assert.AreEqual(page.Floors[1], page.FocusedItem);
    }

    [TestMethod]
    public async Task Left_and_Right_must_do_nothing_in_a_drop_down_with_one_column()
    {
        var page = await GroupedComboBoxPage.LoadAsync(configure: box => box.ItemsPanel = StackPanelTemplate());
        await page.OpenWithKeyboardAsync();
        Assert.ContainsSingle(page.Columns());
        await page.FocusItemAsync(page.Floors[2]);

        await page.PressAsync(VirtualKey.Left);
        Assert.AreEqual(page.Floors[2], page.FocusedItem);
        await page.PressAsync(VirtualKey.Right);
        Assert.AreEqual(page.Floors[2], page.FocusedItem);

        await page.PressAsync(VirtualKey.Down);
        Assert.AreEqual(page.Floors[3], page.FocusedItem);
    }

    [TestMethod]
    public async Task Item_that_gets_the_focus_must_be_scrolled_into_view()
    {
        var names = Enumerable.Range(1, 60).Select(number => $"N{number}");
        var page = await GroupedComboBoxPage.LoadAsync(groups: [new FloorGroup("North", [.. names])]);
        await page.OpenWithKeyboardAsync();
        var scroller = UIHelper.GetChild<ScrollViewer>("ScrollViewer", page.DropDown);
        Assert.IsGreaterThan(0, scroller.ScrollableHeight, "The drop-down shows every item without scrolling, so this test checks nothing.");

        await page.PressAsync(VirtualKey.End);
        AssertInView(page, scroller, page.Floors[^1]);

        await page.PressAsync(VirtualKey.Home);
        AssertInView(page, scroller, page.Floors[0]);
    }

    /// <summary>
    /// The groups of the second case are many, so that several of their keys lie above the selected item.
    /// </summary>
    [TestMethod]
    [DataRow(1, 60, 50)]
    [DataRow(12, 10, 105)]
    public async Task Drop_down_must_open_with_the_selected_item_in_view(int groups, int itemsPerGroup, int selected)
    {
        FloorGroup CreateGroup(int group) => new($"Group {group}", [.. Enumerable.Range(1, itemsPerGroup).Select(number => $"{group}-{number}")]);
        var page = await GroupedComboBoxPage.LoadAsync(configure: box => box.SelectedIndex = selected, groups: [.. Enumerable.Range(1, groups).Select(CreateGroup)]);

        await page.SetDropDownOpenAsync(true);

        var scroller = UIHelper.GetChild<ScrollViewer>("ScrollViewer", page.DropDown);
        Assert.IsGreaterThan(0, scroller.ScrollableHeight, "The drop-down shows every item without scrolling, so this test checks nothing.");
        AssertInView(page, scroller, page.Floors[selected]);
    }

    [TestMethod]
    [DataRow(true, VirtualKey.Enter)]
    [DataRow(false, VirtualKey.Enter)]
    [DataRow(false, VirtualKey.Space)]
    [DataRow(true, VirtualKey.Tab)]
    [DataRow(false, VirtualKey.Tab)]
    public async Task Accepting_key_must_select_the_focused_item_once_and_close_the_drop_down(bool isEditable, VirtualKey key)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        var selections = new List<object?>();
        page.Box.SelectionChanged += (_, _) => selections.Add(page.Box.SelectedItem);
        await page.OpenWithKeyboardAsync();
        await page.PressAsync(VirtualKey.Down);
        var focused = page.FocusedItem;
        Assert.IsNotNull(focused);

        await page.PressAsync(key);

        Assert.AreEqual(focused, page.Box.SelectedItem);
        Assert.AreEqual(focused, Assert.ContainsSingle(selections));
        Assert.AreEqual(focused.ToString(), page.DisplayedText());
        Assert.IsFalse(page.Box.IsDropDownOpen);
        Assert.IsFalse(page.Popup.IsOpen);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Escape_must_close_the_drop_down_and_leave_the_selection_of_the_moment_it_opened(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable, configure: box => box.SelectedIndex = 3);
        await page.OpenWithKeyboardAsync();
        await page.PressAsync(VirtualKey.Up);
        Assert.AreNotEqual(page.Floors[3], page.FocusedItem);

        await page.PressAsync(VirtualKey.Escape);

        Assert.IsFalse(page.Box.IsDropDownOpen);
        Assert.AreEqual(page.Floors[3], page.Box.SelectedItem);
        Assert.AreEqual("N4", page.DisplayedText());
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Keys_that_the_box_uses_must_not_reach_its_parent(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        var reached = CollectUnhandledKeys(page);
        await page.OpenWithKeyboardAsync();

        // Left and Up stay at the edge, and the box uses them all the same
        foreach (var key in (VirtualKey[])[VirtualKey.Left, VirtualKey.Up, VirtualKey.Right, VirtualKey.Down, VirtualKey.End, VirtualKey.Home, VirtualKey.Escape]) await page.PressAsync(key);
        await page.PressAsync(VirtualKey.Down);

        Assert.IsEmpty(reached);
    }

    [TestMethod]
    public async Task Space_must_not_change_the_text_of_an_editable_box_while_the_drop_down_has_the_focus()
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true, configure: box => box.SelectedIndex = 2);
        await page.OpenWithKeyboardAsync();

        await page.PressAsync(VirtualKey.Space);

        Assert.AreEqual("N3", page.TextBox.Text);
        Assert.AreEqual(page.Floors[2], page.Box.SelectedItem);
        Assert.IsTrue(page.Box.IsDropDownOpen);
    }

    [TestMethod]
    [DataRow(VirtualKey.Enter)]
    [DataRow(VirtualKey.Tab)]
    public async Task Accept_key_must_keep_the_typed_text_when_the_drop_down_has_no_item(VirtualKey key)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true, groups: []);
        await page.FocusBoxAsync();
        await page.TypeAsync("XYZ");
        await page.PressAsync(VirtualKey.F4);
        Assert.IsTrue(page.Box.IsDropDownOpen, "F4 did not open the empty drop-down.");

        await page.PressAsync(key);

        Assert.IsFalse(page.Box.IsDropDownOpen);
        Assert.AreEqual("XYZ", page.TextBox.Text);
    }

    [TestMethod]
    [DataRow(VirtualKeyModifiers.Control)]
    [DataRow(VirtualKeyModifiers.Shift)]
    public async Task F4_with_a_modifier_must_pass_the_box_by(VirtualKeyModifiers modifiers)
    {
        var page = await GroupedComboBoxPage.LoadAsync();
        var reached = CollectUnhandledKeys(page);
        await page.FocusBoxAsync();

        await page.PressAsync(VirtualKey.F4, modifiers);

        Assert.IsFalse(page.Box.IsDropDownOpen);
        Assert.Contains(VirtualKey.F4, reached);
    }

    [TestMethod]
    public async Task Keys_of_a_closed_box_must_skip_the_items_that_are_disabled()
    {
        GroupedComboBoxItem[] items =
        [
            new() { Content = "One", IsEnabled = false },
            new() { Content = "Two" },
            new() { Content = "Three", IsEnabled = false },
            new() { Content = "Four" },
            new() { Content = "Five", IsEnabled = false },
        ];
        var page = await GroupedComboBoxPage.LoadAsync(configure: box => box.ItemsSource = items);
        await page.FocusBoxAsync();

        (VirtualKey Key, int Selected)[] steps =
            [(VirtualKey.Down, 1), (VirtualKey.Down, 3), (VirtualKey.Down, 3), (VirtualKey.Up, 1), (VirtualKey.Up, 1), (VirtualKey.End, 3), (VirtualKey.Home, 1)];
        foreach (var (key, selected) in steps)
        {
            await page.PressAsync(key);
            Assert.AreSame(items[selected], page.Box.SelectedItem, $"{key} selected another item.");
        }
    }

    [TestMethod]
    public async Task Down_must_skip_a_row_of_a_closed_box_that_was_disabled_in_the_drop_down()
    {
        var page = await GroupedComboBoxPage.LoadAsync(configure: box => box.SelectedIndex = 0);
        await page.SetDropDownOpenAsync(true);
        page.ContainerOf(page.Floors[1]).IsEnabled = false;
        await page.SetDropDownOpenAsync(false);
        await page.FocusBoxAsync();

        await page.PressAsync(VirtualKey.Down);

        Assert.AreEqual(page.Floors[2], page.Box.SelectedItem);
    }

    private static async Task<List<object?>> WalkAsync(GroupedComboBoxPage page, VirtualKey key, int steps)
    {
        var visited = new List<object?>();
        for (var step = 0; step < steps; step++)
        {
            await page.PressAsync(key);
            visited.Add(page.FocusedItem);
        }

        return visited;
    }

    /// <summary>
    /// Checks that the focus is on an item of <paramref name="column"/> and that no other item of the column is closer to the height of <paramref name="from"/>.
    /// </summary>
    private static void AssertNearest(GroupedComboBoxPage page, Floor from, IReadOnlyList<Floor> column)
    {
        var focused = page.FocusedItem as Floor;

        Assert.IsNotNull(focused, $"No item has the focus after the step from {from}.");
        Assert.Contains(focused, column);
        Assert.AreEqual(column.Min(floor => Distance(page, from, floor)), Distance(page, from, focused), delta: 0.5, $"{focused} is not the item next to {from}.");
    }

    private static double Distance(GroupedComboBoxPage page, Floor one, Floor other) =>
        Math.Abs(MiddleOf(page.BoundsOf(one)) - MiddleOf(page.BoundsOf(other)));

    private static double MiddleOf(Rect bounds) => bounds.Top + (bounds.Height / 2);

    private static void AssertInView(GroupedComboBoxPage page, ScrollViewer scroller, Floor floor)
    {
        var container = page.ContainerOf(floor);
        var bounds = container.TransformToVisual(scroller).TransformBounds(new Rect(0, 0, container.ActualWidth, container.ActualHeight));

        Assert.AreEqual(floor, page.FocusedItem);
        Assert.IsGreaterThan(-0.5, bounds.Top, $"{floor} is above the visible part of the drop-down.");
        Assert.IsLessThan(scroller.ActualHeight + 0.5, bounds.Bottom, $"{floor} is below the visible part of the drop-down.");
    }

    /// <summary>
    /// Collects the keys that reach the parent of the box unhandled.
    /// </summary>
    private static List<VirtualKey> CollectUnhandledKeys(GroupedComboBoxPage page)
    {
        var keys = new List<VirtualKey>();
        page.Panel.KeyDown += (_, e) => keys.Add(e.Key);
        // The drop-down is not inside the panel in the visual tree
        page.DropDown.KeyDown += (_, e) => keys.Add(e.Key);
        return keys;
    }

    private static ItemsPanelTemplate StackPanelTemplate() =>
        (ItemsPanelTemplate)XamlReader.Load("""<ItemsPanelTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><StackPanel /></ItemsPanelTemplate>""");
}
