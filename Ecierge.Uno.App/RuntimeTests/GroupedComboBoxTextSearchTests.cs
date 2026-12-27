namespace Ecierge.Uno.App.RuntimeTests;

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using Ecierge.Uno.Controls;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Windows.System;

using global::Uno.UI.RuntimeTests;

/// <summary>
/// The search of a <see cref="GroupedComboBox"/> that is not editable: the typed text moves the focus of the drop-down to the item that starts with it.
/// </summary>
/// <remarks>
/// The keyboard comes from <see cref="TestInput"/>, so the Windows head reports these tests inconclusive.
/// </remarks>
[TestClass]
[RunsOnUIThread]
public sealed class GroupedComboBoxTextSearchTests
{
    /// <summary>
    /// Longer than the pause that ends a typed text.
    /// </summary>
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(1200);

    [TestMethod]
    public async Task Typing_in_a_closed_box_must_open_the_drop_down_at_the_item_and_leave_the_selection_until_Enter()
    {
        var page = await LoadAsync();
        await page.FocusBoxAsync();

        await page.TypeAsync("34");
        Assert.IsTrue(page.Box.IsDropDownOpen, "The drop-down is closed.");
        Assert.AreEqual("34", NameOf(page.FocusedItem));
        Assert.IsNull(page.Box.SelectedItem, "Typing selected an item.");

        await page.PressAsync(VirtualKey.Enter);
        Assert.IsFalse(page.Box.IsDropDownOpen);
        Assert.AreEqual("34", NameOf(page.Box.SelectedItem));
    }

    [TestMethod]
    [DataRow("3", "31")]
    [DataRow("35", "35")]
    [DataRow("gARAGE", "Garage 1")]
    [DataRow("th", "th-3")]
    public async Task Typed_text_must_focus_the_first_item_that_starts_with_it_whatever_the_case(string text, string expected)
    {
        var page = await LoadAsync();
        await page.OpenWithKeyboardAsync();

        await page.TypeAsync(text);

        Assert.AreEqual(expected, NameOf(page.FocusedItem));
    }

    [TestMethod]
    [DataRow("1")]
    [DataRow("16")]
    public async Task Item_with_exactly_the_typed_text_must_win_over_the_ones_that_only_start_with_it(string selected)
    {
        var page = await LoadAsync();
        page.Box.SelectedItem = page.Floors.Find(floor => floor.Name == selected);
        await page.OpenWithKeyboardAsync();

        await page.TypeAsync("1");

        Assert.AreEqual("1", NameOf(page.FocusedItem));
    }

    [TestMethod]
    [DataRow(true, VirtualKeyModifiers.None)]
    [DataRow(false, VirtualKeyModifiers.None)]
    [DataRow(true, VirtualKeyModifiers.Shift)]
    [DataRow(false, VirtualKeyModifiers.Shift)]
    public async Task Space_must_be_a_part_of_the_text_that_is_being_typed(bool isOpen, VirtualKeyModifiers modifiers)
    {
        var page = await LoadAsync();
        if (isOpen) await page.OpenWithKeyboardAsync();
        else await page.FocusBoxAsync();

        await page.TypeAsync("Garage");
        await TestInput.PressAsync(page.Root, VirtualKey.Space, modifiers, ' ');
        await page.TypeAsync("10");

        Assert.IsTrue(page.Box.IsDropDownOpen, "The space accepted an item.");
        Assert.AreEqual("Garage 10", NameOf(page.FocusedItem));
    }

    [TestMethod]
    public async Task Same_letter_after_a_pause_must_go_on_to_the_next_item_and_around()
    {
        var page = await LoadAsync();
        await page.OpenWithKeyboardAsync();
        var focused = new List<string?>();

        for (var press = 0; press < 3; press++)
        {
            await page.TypeAsync("g");
            focused.Add(NameOf(page.FocusedItem));
            await Task.Delay(Pause);
        }

        Assert.AreSequenceEqual(new List<string?> { "Garage 1", "Garage 10", "Garage 1" }, focused);
    }

    [TestMethod]
    public async Task Arrow_key_must_end_the_typed_text()
    {
        var page = await LoadAsync();
        await page.OpenWithKeyboardAsync();

        await page.TypeAsync("3");
        await page.PressAsync(VirtualKey.Down);
        await page.TypeAsync("1");

        Assert.AreEqual("1", NameOf(page.FocusedItem));
    }

    [TestMethod]
    public async Task Text_of_no_item_must_leave_the_box_as_it_is()
    {
        var page = await LoadAsync();
        await page.FocusBoxAsync();

        await page.TypeAsync("x");
        Assert.IsFalse(page.Box.IsDropDownOpen, "A text of no item opened the drop-down.");

        await page.OpenWithKeyboardAsync();
        var focused = page.FocusedItem;
        await page.TypeAsync("x");
        Assert.AreEqual(focused, page.FocusedItem);
    }

    [TestMethod]
    public async Task Disabled_item_must_not_be_found()
    {
        var page = await LoadAsync();
        await page.DisableItemsAsync("31");
        await page.FocusBoxAsync();

        await page.TypeAsync("3");

        Assert.AreEqual("34", NameOf(page.FocusedItem));
    }

    [TestMethod]
    public async Task Disabled_item_must_not_be_found_in_a_box_that_was_never_open()
    {
        var page = await LoadAsync(box => GroupedComboBoxPage.DisableFromTheStart(box, "31"));
        await page.FocusBoxAsync();

        await page.TypeAsync("3");

        Assert.IsFalse(page.ContainerOf(page.Floors.Find(floor => floor.Name == "31")!).IsEnabled, "The item is not disabled.");
        Assert.AreEqual("34", NameOf(page.FocusedItem));
    }

    [TestMethod]
    public async Task Text_of_a_disabled_item_only_must_leave_a_box_that_was_never_open_as_it_is()
    {
        var page = await LoadAsync(box => GroupedComboBoxPage.DisableFromTheStart(box, "th-3"));
        await page.FocusBoxAsync();

        await page.TypeAsync("t");

        Assert.IsFalse(page.Box.IsDropDownOpen, "The text of a disabled item opened the drop-down.");
        Assert.AreSame(page.Box, page.Focused);
        Assert.IsNull(page.Box.SelectedItem);
    }

    [TestMethod]
    public async Task Escape_after_typing_must_keep_the_selection()
    {
        var page = await LoadAsync();
        var selected = page.Floors[0];
        page.Box.SelectedItem = selected;
        await page.FocusBoxAsync();

        await page.TypeAsync("34");
        await page.PressAsync(VirtualKey.Escape);

        Assert.IsFalse(page.Box.IsDropDownOpen);
        Assert.AreEqual(selected, page.Box.SelectedItem);
    }

    [TestMethod]
    [DataRow(VirtualKeyModifiers.Control)]
    [DataRow(VirtualKeyModifiers.Menu)]
    public async Task Shortcut_must_not_be_searched_for(VirtualKeyModifiers modifiers)
    {
        var page = await LoadAsync();
        await page.FocusBoxAsync();

        await TestInput.PressAsync(page.Root, VirtualKey.G, modifiers, 'g');

        Assert.IsFalse(page.Box.IsDropDownOpen);
    }

    [TestMethod]
    public async Task TextMemberPath_must_give_the_searched_text_of_items_with_a_template()
    {
        var page = await GroupedComboBoxPage.LoadAsync(configure: box =>
        {
            box.ItemTemplate = GroupedComboBoxPage.TextTemplate(nameof(Floor.Name));
            box.TextMemberPath = nameof(Floor.Building);
        });
        await page.FocusBoxAsync();

        await page.TypeAsync("so");
        await page.PressAsync(VirtualKey.Enter);

        Assert.AreEqual(page.Groups[2][0], page.Box.SelectedItem);
        Assert.AreEqual("S1", page.DisplayedText(), "The field does not show the template of the item.");
    }

    private static Task<GroupedComboBoxPage> LoadAsync(Action<GroupedComboBox>? configure = null) =>
        GroupedComboBoxPage.LoadAsync(configure: configure, groups: [new FloorGroup("Common", "1", "16", "2"), new FloorGroup("Garage", "Garage 1", "Garage 10"), new FloorGroup("Residential", "31", "34", "35"), new FloorGroup("Townhouse", "th-3")]);

    private static string? NameOf(object? item) => (item as Floor)?.Name;
}
