namespace Ecierge.Uno.App.RuntimeTests;

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Ecierge.Uno.Controls;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Windows.System;

using global::Uno.UI.RuntimeTests;

/// <summary>
/// The containers of the items of <see cref="GroupedComboBox"/> and the style of its groups.
/// </summary>
[TestClass]
[RunsOnUIThread]
public sealed class GroupedComboBoxItemTests
{
    [TestMethod]
    public async Task Every_item_must_get_a_GroupedComboBoxItem_with_its_template()
    {
        var page = await GroupedComboBoxPage.LoadAsync();

        await page.SetDropDownOpenAsync(true);

        foreach (var floor in page.Floors)
        {
            var container = Assert.IsInstanceOfType<GroupedComboBoxItem>(page.ContainerOf(floor));
            Assert.AreEqual(floor.Name, GroupedComboBoxPage.TextOf(container));
        }
    }

    [TestMethod]
    public async Task GroupedComboBoxItem_in_the_source_must_be_its_own_container()
    {
        GroupedComboBoxItem[] items = [new() { Content = "One" }, new() { Content = "Two" }];
        var page = await GroupedComboBoxPage.LoadAsync(configure: box => box.ItemsSource = items);

        await page.SetDropDownOpenAsync(true);

        foreach (var item in items) Assert.AreSame(item, page.ContainerOf(item));
    }

    [TestMethod]
    public async Task ItemContainerStyle_of_the_app_must_keep_the_template_of_the_items()
    {
        var style = new Style(typeof(GroupedComboBoxItem)) { Setters = { new Setter(FrameworkElement.TagProperty, "App") } };
        var page = await GroupedComboBoxPage.LoadAsync(configure: box => box.ItemContainerStyle = style);

        await page.SetDropDownOpenAsync(true);

        var container = page.ContainerOf(page.Floors[0]);
        Assert.AreEqual("App", container.Tag);
        Assert.IsNotNull(CommonStateOf(container), "The item lost its template.");
        Assert.AreEqual("N1", GroupedComboBoxPage.TextOf(container));
    }

    [TestMethod]
    public async Task Container_of_the_selected_item_must_look_selected()
    {
        var page = await GroupedComboBoxPage.LoadAsync();
        page.Box.SelectedItem = page.Floors[2];

        await page.SetDropDownOpenAsync(true);

        Assert.StartsWith("Selected", CommonStateOf(page.ContainerOf(page.Floors[2])));
        Assert.AreEqual("Normal", CommonStateOf(page.ContainerOf(page.Floors[0])));
    }

    [TestMethod]
    public async Task Source_without_groups_must_work_like_one_group()
    {
        List<Floor> floors = [new("North", "One"), new("North", "Two"), new("North", "Three"), new("North", "Four")];
        var page = await GroupedComboBoxPage.LoadAsync(configure: box => box.ItemsSource = floors);
        Assert.IsNull(page.Box.SelectedItem);

        await page.OpenWithKeyboardAsync();
        Assert.AreEqual(floors[0], page.FocusedItem);
        await page.PressAsync(VirtualKey.Down);
        await page.PressAsync(VirtualKey.Enter);

        Assert.IsFalse(page.Box.IsDropDownOpen);
        Assert.AreEqual(floors[3], page.Box.SelectedItem, "The item under the first one of three columns is the fourth one.");
        Assert.AreEqual("Four", page.DisplayedText());
    }

    [TestMethod]
    public async Task Box_without_a_GroupStyle_must_show_the_keys_of_the_groups()
    {
        Assert.IsFalse(Application.Current.Resources.ContainsKey("DefaultGroupedComboBoxGroupStyle"), "The box must not need a resource that the app merges.");

        var page = await GroupedComboBoxPage.LoadAsync(configure: box => box.GroupStyle.Clear());

        var header = (FrameworkElement)Assert.ContainsSingle(page.Box.GroupStyle).HeaderTemplate.LoadContent()!;
        header.DataContext = page.Groups[1];
        Assert.AreEqual("East", Assert.IsInstanceOfType<TextBlock>(header).Text);
    }

    [TestMethod]
    public async Task GroupStyle_of_the_app_must_be_the_only_one()
    {
        var groupStyle = new GroupStyle { HeaderTemplate = GroupedComboBoxPage.TextTemplate(nameof(FloorGroup.Key)) };

        var page = await GroupedComboBoxPage.LoadAsync(configure: box =>
        {
            box.GroupStyle.Clear();
            box.GroupStyle.Add(groupStyle);
        });

        Assert.AreSame(groupStyle, Assert.ContainsSingle(page.Box.GroupStyle));
    }

    [TestMethod]
    public async Task Boxes_without_a_GroupStyle_must_not_share_one()
    {
        var first = await GroupedComboBoxPage.LoadAsync(configure: box => box.GroupStyle.Clear());
        var firstStyle = Assert.ContainsSingle(first.Box.GroupStyle);

        var second = await GroupedComboBoxPage.LoadAsync(configure: box => box.GroupStyle.Clear());

        Assert.AreNotSame(firstStyle, Assert.ContainsSingle(second.Box.GroupStyle));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Box_must_show_the_content_of_an_item_that_is_its_own_container(bool isEditable)
    {
        GroupedComboBoxItem[] items = [new() { Content = "One" }, new() { Content = new TextBlock { Text = "Two" } }];
        var page = await GroupedComboBoxPage.LoadAsync(isEditable, configure: box => box.ItemsSource = items);

        page.Box.SelectedItem = items[0];
        await UIHelper.WaitForIdle();
        Assert.AreEqual("One", page.DisplayedText());

        page.Box.SelectedItem = items[1];
        await UIHelper.WaitForIdle();
        Assert.AreEqual("Two", page.DisplayedText());
    }

    [TestMethod]
    public async Task Item_that_is_enabled_again_must_leave_the_disabled_state()
    {
        var page = await GroupedComboBoxPage.LoadAsync();
        await page.SetDropDownOpenAsync(true);
        var container = page.ContainerOf(page.Floors[0]);
        var templateRoot = (FrameworkElement)VisualTreeHelper.GetChild(container, 0);
        IEnumerable<string?> CurrentStates() => VisualStateManager.GetVisualStateGroups(templateRoot).Select(group => group.CurrentState?.Name);

        container.IsEnabled = false;
        await UIHelper.WaitForIdle();
        Assert.Contains("Disabled", CurrentStates().ToList());

        container.IsEnabled = true;
        await UIHelper.WaitForIdle();
        Assert.DoesNotContain("Disabled", CurrentStates().ToList());
    }

    [TestMethod]
    public async Task ItemTemplateSelector_must_give_the_items_and_the_field_their_template()
    {
        var page = await GroupedComboBoxPage.LoadAsync(configure: box =>
        {
            box.ItemTemplateSelector = new BuildingTemplateSelector();
            box.SelectedIndex = 0;
        });

        await page.SetDropDownOpenAsync(true);

        Assert.AreEqual("North", GroupedComboBoxPage.TextOf(page.ContainerOf(page.Floors[0])));
        Assert.AreEqual("North", page.DisplayedText());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Field_must_show_an_item_that_is_its_own_container_with_the_template_of_that_item(bool bySelector)
    {
        var row = new GroupedComboBoxItem { Content = new Floor("East", "E1") };
        if (bySelector) row.ContentTemplateSelector = new BuildingTemplateSelector();
        else row.ContentTemplate = GroupedComboBoxPage.TextTemplate(nameof(Floor.Building));
        var page = await GroupedComboBoxPage.LoadAsync(configure: box => box.ItemsSource = new[] { row });

        page.Box.SelectedItem = row;
        await UIHelper.WaitForIdle();

        Assert.AreEqual("East", page.DisplayedText());
    }

    [TestMethod]
    public async Task Closed_box_must_show_the_text_of_a_TextBlock_item_and_leave_the_element_to_its_row()
    {
        TextBlock[] items = [new() { Text = "One" }, new() { Text = "Two" }];
        var page = await GroupedComboBoxPage.LoadAsync(configure: box => box.ItemsSource = items);
        await page.SetDropDownOpenAsync(true);
        await page.SetDropDownOpenAsync(false);

        page.Box.SelectedItem = items[1];
        await UIHelper.WaitForIdle();
        Assert.AreEqual("Two", page.DisplayedText());
        await page.SetDropDownOpenAsync(true);

        Assert.AreEqual("Two", GroupedComboBoxPage.TextOf(page.ContainerOf(items[1])));
    }

    [TestMethod]
    public async Task Closed_box_with_an_ItemTemplate_must_show_the_text_of_a_TextBlock_item()
    {
        TextBlock[] items = [new() { Text = "One" }, new() { Text = "Two" }];
        var page = await GroupedComboBoxPage.LoadAsync(configure: box =>
        {
            box.ItemTemplate = GroupedComboBoxPage.TextTemplate(nameof(TextBlock.Text));
            box.ItemsSource = items;
        });

        page.Box.SelectedItem = items[1];
        await UIHelper.WaitForIdle();

        Assert.AreEqual("Two", page.DisplayedText());
    }

    [TestMethod]
    public async Task Row_that_is_reused_for_another_item_must_not_keep_the_look_of_the_selected_one()
    {
#if WINDOWS
        Assert.Inconclusive("WinUI does not accept an ItemsStackPanel as the items panel of this control.");
#endif
        var names = Enumerable.Range(1, 200).Select(number => $"Item {number}").ToArray();
        var page = await GroupedComboBoxPage.LoadAsync(configure: box =>
        {
            box.ItemsPanel = VirtualizingPanelTemplate();
            box.ItemsSource = names;
        });
        page.Box.SelectedIndex = 1;
        await page.SetDropDownOpenAsync(true);

        page.Box.ScrollIntoView(names[^1]);
        await UIHelper.WaitForIdle();

        var rows = UIHelper.GetChildren<GroupedComboBoxItem>(page.DropDown).ToList();
        Assert.IsLessThan(names.Length, rows.Count, "The panel did not reuse its rows.");
        Assert.IsEmpty(rows.Where(row => !row.IsSelected && CommonStateOf(row)?.Contains("Selected") == true).Select(GroupedComboBoxPage.TextOf));
    }

    private static ItemsPanelTemplate VirtualizingPanelTemplate() =>
        (ItemsPanelTemplate)XamlReader.Load("""<ItemsPanelTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><ItemsStackPanel /></ItemsPanelTemplate>""");

    private static string? CommonStateOf(DependencyObject container) =>
        VisualTreeHelper.GetChildrenCount(container) == 0
            ? null
            : VisualStateManager.GetVisualStateGroups((FrameworkElement)VisualTreeHelper.GetChild(container, 0)).SingleOrDefault(group => group.Name == "CommonStates")?.CurrentState?.Name;
}

/// <summary>
/// Shows the building of a floor instead of its name.
/// </summary>
internal sealed partial class BuildingTemplateSelector : DataTemplateSelector
{
    private readonly DataTemplate template = GroupedComboBoxPage.TextTemplate(nameof(Floor.Building));

    protected override DataTemplate SelectTemplateCore(object item) => template;

    protected override DataTemplate SelectTemplateCore(object item, DependencyObject container) => template;
}
