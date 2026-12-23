namespace Ecierge.Uno.App.RuntimeTests;

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.Collections;

using Ecierge.Uno.Controls;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Windows.System;

using global::Uno.UI.RuntimeTests;

/// <summary>
/// <see cref="GroupedComboBox"/> whose items are value objects: an equal value selects an item, and equal items of two groups stay two rows.
/// </summary>
/// <remarks>
/// The box reads a struct from its source as a new object every time, and a record as the same object, so most tests run with both.
/// The second item of the first group is equal to the first item of the second group.
/// </remarks>
[TestClass]
[RunsOnUIThread]
public sealed class GroupedComboBoxValueObjectTests
{
    [TestMethod]
    [DataRow(true, true)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(false, false)]
    public async Task Equal_value_must_select_its_item(bool isStruct, bool isEditable)
    {
        var page = await LoadAsync(isStruct, isEditable);

        page.Box.SelectedItem = ValueOf(isStruct, 30);
        await UIHelper.WaitForIdle();

        Assert.AreEqual(3, page.Box.SelectedIndex);
        Assert.AreEqual("30 EUR", page.DisplayedText());
        await page.SetDropDownOpenAsync(true);
        Assert.AreEqual(3, FocusedIndexOf(page));
        AssertSelectedRow(page, 3);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Equal_value_must_select_its_item_before_the_box_loads(bool isStruct)
    {
        var page = await LoadAsync(isStruct, configure: box => box.SelectedItem = ValueOf(isStruct, 30));

        Assert.AreEqual(3, page.Box.SelectedIndex);
        Assert.AreEqual("30 EUR", page.DisplayedText());
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Equal_SelectedValue_must_select_its_item(bool isStruct)
    {
        RequireEqualityIn(nameof(Selector.SelectedValue));
        var page = await LoadAsync(isStruct);

        page.Box.SelectedValue = ValueOf(isStruct, 30);
        await UIHelper.WaitForIdle();

        Assert.AreEqual(3, page.Box.SelectedIndex);
        Assert.AreEqual("30 EUR", page.DisplayedText());
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Equal_value_must_select_its_item_in_groups_that_are_not_observable(bool isStruct)
    {
#if WINDOWS
        Assert.Inconclusive("WinUI looks for an equal item only in groups that are observable.");
#endif
        var groups = new[] { 10, 20, 30 }.GroupBy(amount => amount < 30 ? "Standard" : "Deluxe", amount => ValueOf(isStruct, amount));
        var page = await LoadAsync(isStruct, groups: groups);

        page.Box.SelectedItem = ValueOf(isStruct, 30);
        await UIHelper.WaitForIdle();

        Assert.AreEqual(2, page.Box.SelectedIndex);
        Assert.AreEqual("30 EUR", page.DisplayedText());
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Value_that_no_item_is_equal_to_must_select_nothing(bool isStruct)
    {
        var page = await LoadAsync(isStruct);

        page.Box.SelectedItem = ValueOf(isStruct, 40);
        await UIHelper.WaitForIdle();

        Assert.AreEqual(-1, page.Box.SelectedIndex);
        Assert.IsNull(page.Box.SelectedItem);
        Assert.IsTrue(page.IsPlaceholderShown(), "The placeholder is not shown.");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Equal_value_that_replaces_the_selected_one_must_keep_its_item_selected(bool isStruct)
    {
        var page = await LoadAsync(isStruct);
        await page.SetDropDownOpenAsync(true);
        page.Box.SelectedItem = ValueOf(isStruct, 30);

        page.Box.SelectedItem = ValueOf(isStruct, 30);
        await UIHelper.WaitForIdle();

        Assert.AreEqual(3, page.Box.SelectedIndex);
        Assert.AreEqual("30 EUR", page.DisplayedText());
        AssertSelectedRow(page, 3);
    }

    [TestMethod]
    [DataRow(nameof(Selector.SelectedItem), true)]
    [DataRow(nameof(Selector.SelectedItem), false)]
    [DataRow(nameof(Selector.SelectedValue), true)]
    [DataRow(nameof(Selector.SelectedValue), false)]
    public async Task Bound_value_must_select_its_item_and_follow_the_selection(string property, bool isEditable)
    {
        RequireEqualityIn(property);
        var order = new Order { Price = new Money(20, "EUR") };
        var page = await LoadAsync(isStruct: true, isEditable, box => Bind(box, property, order));
        Assert.AreEqual(1, page.Box.SelectedIndex);
        Assert.AreEqual("20 EUR", page.DisplayedText());

        page.Box.SelectedIndex = 3;
        await UIHelper.WaitForIdle();
        Assert.AreEqual(new Money(30, "EUR"), order.Price);

        order.Price = new Money(10, "EUR");
        await UIHelper.WaitForIdle();
        Assert.AreEqual(0, page.Box.SelectedIndex);
        Assert.AreEqual("10 EUR", page.DisplayedText());

        order.Price = null;
        await UIHelper.WaitForIdle();
        Assert.AreEqual(-1, page.Box.SelectedIndex);
        Assert.IsTrue(page.IsPlaceholderShown(), "The placeholder did not come back.");

        page.Box.SelectedIndex = 3;
        await UIHelper.WaitForIdle();
        Assert.AreEqual(new Money(30, "EUR"), order.Price);
    }

    [TestMethod]
    [DataRow(nameof(Selector.SelectedItem))]
    [DataRow(nameof(Selector.SelectedValue))]
    public async Task Bound_value_must_leave_the_second_of_two_equal_items_selected(string property)
    {
        var order = new Order { Price = new Money(20, "EUR") };
        var page = await LoadAsync(isStruct: true, configure: box => Bind(box, property, order));
        await page.OpenWithKeyboardAsync();
        await FocusRowAsync(page, 2);

        await page.PressAsync(VirtualKey.Enter);

        Assert.AreEqual(2, page.Box.SelectedIndex);
        Assert.AreEqual(new Money(20, "EUR"), order.Price);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Accepted_item_must_be_the_only_selected_one_of_two_equal_items(bool isStruct)
    {
        var page = await LoadAsync(isStruct);

        foreach (var accepted in (int[])[2, 1, 2])
        {
            await page.OpenWithKeyboardAsync();
            await FocusRowAsync(page, accepted);
            await page.PressAsync(VirtualKey.Enter);
            Assert.AreEqual(accepted, page.Box.SelectedIndex);
            Assert.AreEqual("20 EUR", page.DisplayedText());

            await page.PressAsync(VirtualKey.F4);
            Assert.AreEqual(accepted, FocusedIndexOf(page), "The drop-down opened on another item.");
            AssertSelectedRow(page, accepted);
            await page.PressAsync(VirtualKey.Escape);
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Clicked_item_must_be_the_only_selected_one_of_two_equal_items(bool isStruct)
    {
        var pointer = TestInput.RequirePointer();
        var page = await LoadAsync(isStruct);
        try
        {
            foreach (var clicked in (int[])[2, 1, 2])
            {
                await page.SetDropDownOpenAsync(true);
                pointer.Tap(RowOf(page, clicked));
                await UIHelper.WaitForIdle();
                // Without it the injector loses one of the next taps: no element gets it
                pointer.CleanupPointers();
                Assert.IsFalse(page.Box.IsDropDownOpen);
                Assert.AreEqual(clicked, page.Box.SelectedIndex);

                await page.SetDropDownOpenAsync(true);
                Assert.AreEqual(clicked, FocusedIndexOf(page), "The drop-down opened on another item.");
                AssertSelectedRow(page, clicked);
                await page.SetDropDownOpenAsync(false);
            }
        }
        finally
        {
            pointer.CleanupPointers();
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Up_and_Down_must_pass_two_equal_items_of_a_closed_box(bool isStruct)
    {
        var page = await LoadAsync(isStruct);
        await page.FocusBoxAsync();

        foreach (var index in (int[])[0, 1, 2, 3])
        {
            await page.PressAsync(VirtualKey.Down);
            Assert.AreEqual(index, page.Box.SelectedIndex);
        }

        foreach (var index in (int[])[2, 1, 0])
        {
            await page.PressAsync(VirtualKey.Up);
            Assert.AreEqual(index, page.Box.SelectedIndex);
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Typed_text_must_select_a_value(bool isStruct)
    {
        var page = await LoadAsync(isStruct, isEditable: true);
        await page.FocusBoxAsync();

        await page.TypeAsync("30 eur");

        Assert.AreEqual(3, page.Box.SelectedIndex);
        Assert.AreEqual("30 eur", page.TextBox.Text, "The typed text changed.");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task DisplayMemberPath_and_the_templates_must_read_the_properties_of_a_struct(bool isEditable)
    {
        var page = await LoadAsync(isStruct: true, isEditable, box => box.DisplayMemberPath = nameof(Money.Currency));

        page.Box.SelectedIndex = 0;
        await page.SetDropDownOpenAsync(true);

        Assert.AreEqual("EUR", page.DisplayedText());
        Assert.AreEqual("EUR", GroupedComboBoxPage.TextOf(RowOf(page, 0)));

        if (isEditable) return;
        page.Box.DisplayMemberPath = string.Empty;
        page.Box.ItemTemplate = GroupedComboBoxPage.TextTemplate(nameof(Money.Amount));
        await UIHelper.WaitForIdle();

        Assert.AreEqual("10", page.DisplayedText());
        Assert.AreEqual("10", GroupedComboBoxPage.TextOf(RowOf(page, 0)));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Drop_down_must_open_on_the_selected_one_of_two_equal_items(bool isStruct)
    {
        var page = await LoadAsync(isStruct);
        page.Box.SelectedIndex = 2;
        var selections = 0;
        page.Box.SelectionChanged += (_, _) => selections++;

        await page.SetDropDownOpenAsync(true);

        Assert.AreEqual(2, page.Box.SelectedIndex);
        Assert.AreEqual(2, FocusedIndexOf(page));
        AssertSelectedRow(page, 2);
#if WINDOWS
        // WinUI reads the struct from the source again and reports the new object as a new selection
        if (isStruct) return;
#endif
        Assert.AreEqual(0, selections, "Opening the drop-down changed the selection.");
    }

    [TestMethod]
    [DataRow(true, 0)]
    [DataRow(true, 1)]
    [DataRow(false, 0)]
    [DataRow(false, 1)]
    public async Task Change_of_a_group_must_keep_the_selection_on_the_second_of_two_equal_items(bool isStruct, int changedGroup)
    {
        IList[] groups = GroupsOf(isStruct);
        var page = await LoadAsync(isStruct, groups: groups);
        await page.SetDropDownOpenAsync(true);
        page.Box.SelectedIndex = 2;

        groups[changedGroup].Add(ValueOf(isStruct, 25));
        await UIHelper.WaitForIdle();

        var selected = changedGroup == 0 ? 3 : 2;
        Assert.AreEqual(selected, page.Box.SelectedIndex);
        AssertSelectedRow(page, selected);
    }

    [TestMethod]
    [DataRow(true, 0)]
    [DataRow(true, 1)]
    [DataRow(false, 0)]
    [DataRow(false, 1)]
    public async Task Change_of_a_group_must_keep_the_focus_on_the_second_of_two_equal_items(bool isStruct, int changedGroup)
    {
        IList[] groups = GroupsOf(isStruct);
        var page = await LoadAsync(isStruct, groups: groups);
        await page.SetDropDownOpenAsync(true);
        await FocusRowAsync(page, 2);

        groups[changedGroup].Add(ValueOf(isStruct, 25));
        await UIHelper.WaitForIdle();

        Assert.AreEqual(changedGroup == 0 ? 3 : 2, FocusedIndexOf(page));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Removing_the_first_of_two_equal_items_must_keep_the_focus_on_the_second_one(bool isStruct)
    {
        IList[] groups = GroupsOf(isStruct);
        var page = await LoadAsync(isStruct, groups: groups);
        await page.SetDropDownOpenAsync(true);
        await FocusRowAsync(page, 2);

        groups[0].RemoveAt(1);
        await UIHelper.WaitForIdle();

        Assert.AreEqual(1, FocusedIndexOf(page));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Removing_an_equal_item_before_the_focused_one_must_keep_the_focus_on_it(bool wholeGroup)
    {
        var groups = ThreeGroupsWithAnEqualItem();
        var page = await LoadAsync(groups);
        await page.SetDropDownOpenAsync(true);
        await FocusRowAsync(page, 2);

        if (wholeGroup) groups.RemoveAt(0);
        else groups[0].RemoveAt(1);
        await UIHelper.WaitForIdle();

        Assert.AreEqual(wholeGroup ? 0 : 1, FocusedIndexOf(page));
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    public async Task Adding_an_equal_item_before_the_focused_one_must_keep_the_focus_on_it(int changedGroup)
    {
        var groups = ThreeGroupsWithAnEqualItem();
        var page = await LoadAsync(groups);
        await page.SetDropDownOpenAsync(true);
        await FocusRowAsync(page, 2);

        groups[changedGroup].Insert(0, StructOf(20));
        await UIHelper.WaitForIdle();

        Assert.AreEqual(3, FocusedIndexOf(page));
    }

    /// <summary>
    /// Three groups with an item of the same value each. The one of the second group is at index 2.
    /// </summary>
    private static ObservableCollection<ObservableGroup<string, Money>> ThreeGroupsWithAnEqualItem() =>
        [new("Standard", [StructOf(10), StructOf(20)]), new("Deluxe", [StructOf(20), StructOf(30)]), new("Suite", [StructOf(20), StructOf(40)])];

    private static Task<GroupedComboBoxPage> LoadAsync(ObservableCollection<ObservableGroup<string, Money>> groups) =>
        GroupedComboBoxPage.LoadAsync(configure: box => box.ItemsSource = new CollectionViewSource { IsSourceGrouped = true, Source = groups }.View);

    private static Task<GroupedComboBoxPage> LoadAsync(bool isStruct, bool isEditable = false, Action<GroupedComboBox>? configure = null, IEnumerable<object>? groups = null) =>
        GroupedComboBoxPage.LoadAsync(isEditable, box =>
        {
            box.ItemsSource = new CollectionViewSource { IsSourceGrouped = true, Source = new List<object>(groups ?? GroupsOf(isStruct)) }.View;
            configure?.Invoke(box);
        });

    private static IList[] GroupsOf(bool isStruct) => isStruct ? GroupsOf(StructOf) : GroupsOf(RecordOf);

    private static IList[] GroupsOf<T>(Func<int, T> create) =>
        [new ObservableGroup<string, T>("Standard", new[] { create(10), create(20) }), new ObservableGroup<string, T>("Deluxe", new[] { create(20), create(30) })];

    /// <summary>
    /// A new value that is equal to every other one with the same amount.
    /// </summary>
    private static object ValueOf(bool isStruct, int amount) => isStruct ? StructOf(amount) : RecordOf(amount);

    private static Money StructOf(int amount) => new(amount, "EUR");

    private static Floor RecordOf(int amount) => new("Price", $"{amount} EUR");

    /// <summary>
    /// WinUI finds the item of a value object that is equal to it, but not the same, only through <see cref="Selector.SelectedItem"/>.
    /// </summary>
    private static void RequireEqualityIn(string property)
    {
#if WINDOWS
        if (property != nameof(Selector.SelectedItem)) Assert.Inconclusive($"WinUI compares value objects in {property} by reference.");
#endif
    }

    private static void Bind(GroupedComboBox box, string property, Order order) =>
        box.SetBinding(
            property == nameof(Selector.SelectedItem) ? Selector.SelectedItemProperty : Selector.SelectedValueProperty,
            new Binding { Source = order, Path = new PropertyPath(nameof(Order.Price)), Mode = BindingMode.TwoWay });

    private static SelectorItem RowOf(GroupedComboBoxPage page, int index) => (SelectorItem)page.Box.ContainerFromIndex(index);

    private static async Task FocusRowAsync(GroupedComboBoxPage page, int index)
    {
        RowOf(page, index).Focus(FocusState.Keyboard);
        await UIHelper.WaitForIdle();
        Assert.AreEqual(index, FocusedIndexOf(page), "The row did not take the focus.");
    }

    private static int FocusedIndexOf(GroupedComboBoxPage page) => page.Focused is SelectorItem row ? page.Box.IndexFromContainer(row) : -1;

    private static void AssertSelectedRow(GroupedComboBoxPage page, int index) =>
        Assert.AreEqual(index, Assert.ContainsSingle(Enumerable.Range(0, page.Box.Items.Count).Where(row => RowOf(page, row).IsSelected)));
}

/// <summary>
/// The owner of the value that a box is bound to.
/// </summary>
internal sealed partial class Order : ObservableObject
{
#pragma warning disable MVVMTK0045 // Using [ObservableProperty] on fields is not AOT compatible for WinRT
    [ObservableProperty]
    private Money? price;
#pragma warning restore MVVMTK0045 // Using [ObservableProperty] on fields is not AOT compatible for WinRT
}
