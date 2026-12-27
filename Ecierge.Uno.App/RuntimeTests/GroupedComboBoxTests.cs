namespace Ecierge.Uno.App.RuntimeTests;

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;

using Ecierge.Uno.Controls;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Windows.Foundation;
using Windows.System;

using global::Uno.UI.RuntimeTests;

/// <summary>
/// What <see cref="GroupedComboBox"/> shows, how its drop-down opens and closes, and how an item gets selected with the pointer, by typing and from code.
/// </summary>
/// <remarks>
/// The keyboard is covered by <see cref="GroupedComboBoxKeyboardTests"/> and the focus by <see cref="GroupedComboBoxFocusTests"/>.
/// </remarks>
[TestClass]
[RunsOnUIThread]
public sealed class GroupedComboBoxTests
{
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Box_bound_to_a_collection_view_must_start_without_a_selection_and_show_the_placeholder(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);

        Assert.IsNull(page.Box.SelectedItem, "The box selected the current item of the collection view.");
        Assert.AreEqual(-1, page.Box.SelectedIndex);
        Assert.IsTrue(page.IsPlaceholderShown(), "The placeholder is not shown.");
        Assert.AreEqual("Select a floor", page.Placeholder.Text);
        Assert.AreEqual(string.Empty, page.DisplayedText());
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Selecting_an_item_from_code_must_show_it_instead_of_the_placeholder(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);

        page.Box.SelectedItem = page.Floors[2];
        await UIHelper.WaitForIdle();

        Assert.AreEqual("N3", page.DisplayedText());
        Assert.IsFalse(page.IsPlaceholderShown(), "The placeholder covers the selection.");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Selection_made_before_loading_must_be_kept_and_shown(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable, configure: box => box.SelectedIndex = 6);

        Assert.AreEqual(page.Floors[6], page.Box.SelectedItem);
        Assert.AreEqual("S1", page.DisplayedText());
        Assert.IsFalse(page.IsPlaceholderShown(), "The placeholder covers the selection.");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Clearing_the_selection_must_bring_the_placeholder_back(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        page.Box.SelectedItem = page.Floors[0];
        await UIHelper.WaitForIdle();

        page.Box.SelectedItem = null;
        await UIHelper.WaitForIdle();

        Assert.AreEqual(string.Empty, page.DisplayedText());
        Assert.IsTrue(page.IsPlaceholderShown(), "The placeholder did not come back.");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Placeholder_must_start_where_the_text_of_the_selection_starts(bool hasOwnPadding)
    {
        var page = await GroupedComboBoxPage.LoadAsync(configure: box =>
        {
            if (hasOwnPadding) box.Padding = new Thickness(30, 5, 0, 7);
        });
        var placeholderLeft = LeftOf(page.Placeholder, page.Box) + page.Placeholder.Padding.Left;

        page.Box.SelectedItem = page.Floors[0];
        await UIHelper.WaitForIdle();
        page.Box.UpdateLayout();
        var textLeft = LeftOf(UIHelper.GetChildren<TextBlock>(page.Field).Single(), page.Box);

        Assert.AreEqual(textLeft, placeholderLeft, delta: 1.5);
        Assert.AreEqual(page.Box.Padding, page.TextBox.Padding, "The text box has a padding of its own.");
    }

    [TestMethod]
    public async Task ItemTemplate_must_show_the_selection_and_nothing_while_there_is_none()
    {
        var page = await GroupedComboBoxPage.LoadAsync(configure: box =>
        {
            box.DataContext = new Floor("Page", "Data of the page");
            box.ItemTemplate = GroupedComboBoxPage.TextTemplate(nameof(Floor.Building));
        });
        Assert.AreEqual(string.Empty, page.DisplayedText(), "The template got the data context of the page.");

        page.Box.SelectedItem = page.Floors[5];
        await UIHelper.WaitForIdle();
        Assert.AreEqual("East", page.DisplayedText());

        page.Box.ItemTemplate = GroupedComboBoxPage.TextTemplate(nameof(Floor.Name));
        await UIHelper.WaitForIdle();
        Assert.AreEqual("E1", page.DisplayedText(), "The box shows the selection with the replaced template.");

        page.Box.SelectedItem = null;
        await UIHelper.WaitForIdle();
        Assert.AreEqual(string.Empty, page.DisplayedText(), "The template got the data context of the page.");
    }

    [TestMethod]
    public void Box_must_have_no_PlaceholderText_of_its_own() => Assert.AreEqual(string.Empty, new GroupedComboBox().PlaceholderText);

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Box_must_leave_the_PlaceholderText_of_the_app_alone(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);

        page.Box.SelectedItem = page.Floors[0];
        await UIHelper.WaitForIdle();
        Assert.AreEqual("Select a floor", page.Box.PlaceholderText, "Selecting an item overwrote the placeholder of the app.");

        page.Box.PlaceholderText = "Pick one";
        page.Box.SelectedItem = null;
        await UIHelper.WaitForIdle();
        Assert.AreEqual("Pick one", page.Placeholder.Text, "The box shows a placeholder that the app replaced.");
    }

    [TestMethod]
    public async Task Header_and_description_must_take_space_only_when_they_are_set()
    {
        var page = await GroupedComboBoxPage.LoadAsync();
        var header = UIHelper.GetChild<ContentPresenter>("HeaderContentPresenter", page.Box);
        var description = UIHelper.GetChild<ContentPresenter>("DescriptionContentPresenter", page.Box);
        Assert.AreEqual(Visibility.Collapsed, header.Visibility);
        Assert.AreEqual(Visibility.Collapsed, description.Visibility);

        page.Box.Header = "Floor";
        page.Box.Description = "Where the meeting is";
        await UIHelper.WaitForIdle();

        Assert.AreEqual(Visibility.Visible, header.Visibility);
        Assert.AreEqual(Visibility.Visible, description.Visibility);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Field_that_takes_the_focus_must_carry_the_accessible_name_of_the_box(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable, configure: box => AutomationProperties.SetName(box, "Floor"));

        var field = isEditable ? (FrameworkElement)page.TextBox : page.Field;

        Assert.AreEqual("Floor", AutomationProperties.GetName(field));
    }

    [TestMethod]
    public async Task Placeholder_must_have_a_color_of_the_theme_and_the_font_of_the_box()
    {
        var page = await GroupedComboBoxPage.LoadAsync(configure: box =>
        {
            box.FontSize = 20;
            box.FontWeight = Microsoft.UI.Text.FontWeights.Bold;
            box.FontFamily = new FontFamily("Consolas");
        });

        Assert.IsNotNull(page.Placeholder.Foreground, "The placeholder has no color.");
        Assert.AreEqual(page.Box.FontSize, page.Placeholder.FontSize);
        Assert.AreEqual(page.Box.FontWeight.Weight, page.Placeholder.FontWeight.Weight);
        Assert.AreEqual(page.Box.FontFamily.Source, page.Placeholder.FontFamily.Source);
    }

    [TestMethod]
    public async Task Box_that_is_not_editable_must_be_named_after_its_header_unless_the_app_names_it()
    {
        var page = await GroupedComboBoxPage.LoadAsync(configure: box => box.Header = "Floor");
        var peer = FrameworkElementAutomationPeer.CreatePeerForElement(page.Box);

        Assert.AreEqual("Floor", peer.GetName());

        page.Box.Header = "Level";
        Assert.AreEqual("Level", peer.GetName());

        AutomationProperties.SetName(page.Box, "Storey");
        Assert.AreEqual("Storey", peer.GetName());
    }

    [TestMethod]
    public async Task Switching_IsEditable_must_keep_the_selection_and_show_it_in_the_other_field()
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true);
        page.Box.SelectedItem = page.Floors[3];
        await UIHelper.WaitForIdle();

        page.Box.IsEditable = false;
        await UIHelper.WaitForIdle();
        Assert.AreEqual(page.Floors[3], page.Box.SelectedItem);
        Assert.AreEqual(Visibility.Collapsed, page.TextBox.Visibility);
        Assert.AreEqual("N4", page.DisplayedText());

        page.Box.IsEditable = true;
        await UIHelper.WaitForIdle();
        Assert.AreEqual(page.Floors[3], page.Box.SelectedItem);
        Assert.AreEqual(Visibility.Visible, page.TextBox.Visibility);
        Assert.AreEqual("N4", page.DisplayedText());
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task SelectedValue_must_follow_SelectedValuePath(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable, configure: box => box.SelectedValuePath = nameof(Floor.Name));

        page.Box.SelectedItem = page.Floors[5];
        await UIHelper.WaitForIdle();

        Assert.AreEqual("E1", page.Box.SelectedValue);
        Assert.AreEqual(page.Floors[5], page.Box.SelectedItem);
    }

    [TestMethod]
    public void LightDismissOverlayMode_must_be_Auto_by_default() =>
        Assert.AreEqual(LightDismissOverlayMode.Auto, new GroupedComboBox().LightDismissOverlayMode);

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Drop_down_button_must_open_and_close_the_drop_down(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);

        await page.ToggleWithButtonAsync();
        Assert.IsTrue(page.Box.IsDropDownOpen);
        Assert.IsTrue(page.Popup.IsOpen);

        await page.ToggleWithButtonAsync();
        Assert.IsFalse(page.Box.IsDropDownOpen);
        Assert.IsFalse(page.Popup.IsOpen);

        await page.ToggleWithButtonAsync();
        Assert.IsTrue(page.Box.IsDropDownOpen, "The drop-down did not open for the second time.");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task IsDropDownOpen_must_open_and_close_the_drop_down(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);

        await page.SetDropDownOpenAsync(true);
        Assert.IsTrue(page.Popup.IsOpen);

        await page.SetDropDownOpenAsync(false);
        Assert.IsFalse(page.Popup.IsOpen);
        Assert.IsFalse(page.Box.IsDropDownOpen);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Drop_down_opened_again_right_after_closing_must_stay_open(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        await page.SetDropDownOpenAsync(true);

        page.Box.IsDropDownOpen = false;
        await page.SetDropDownOpenAsync(true);

        Assert.IsTrue(page.Box.IsDropDownOpen, "The late event of the closed popup closed the drop-down.");
        Assert.IsTrue(page.Popup.IsOpen);
    }

    [TestMethod]
    public async Task IsDropDownOpen_set_before_loading_must_open_the_drop_down()
    {
        var page = await GroupedComboBoxPage.LoadAsync(configure: box => box.IsDropDownOpen = true);

        Assert.IsTrue(page.Popup.IsOpen);
        Assert.IsTrue(page.Box.IsDropDownOpen);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Opening_the_drop_down_must_select_nothing_and_show_one_popup(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);

        await page.SetDropDownOpenAsync(true);

        Assert.IsNull(page.Box.SelectedItem);
        Assert.ContainsSingle(VisualTreeHelper.GetOpenPopupsForXamlRoot(page.Root));
    }

    [TestMethod]
    public async Task Open_drop_down_must_show_every_item()
    {
        var page = await GroupedComboBoxPage.LoadAsync();

        await page.SetDropDownOpenAsync(true);

        var texts = TextsOf(page);
        foreach (var floor in page.Floors) Assert.Contains(floor.Name, texts);
    }

    [TestMethod]
    public async Task Open_drop_down_must_show_the_key_of_every_group()
    {
        var page = await GroupedComboBoxPage.LoadAsync();

        await page.SetDropDownOpenAsync(true);

#if WINDOWS
        var texts = TextsOf(page);
        foreach (var group in page.Groups) Assert.Contains(group.Key, texts);
#else
        Assert.Inconclusive("Uno does not create the headers of the groups: https://github.com/unoplatform/uno/issues/21019.");
#endif
    }

    [TestMethod]
    public async Task Item_template_must_have_the_states_that_a_selected_item_goes_to_under_the_pointer()
    {
        var page = await GroupedComboBoxPage.LoadAsync();
        await page.SetDropDownOpenAsync(true);

        var templateRoot = (FrameworkElement)VisualTreeHelper.GetChild(page.ContainerOf(page.Floors[0]), 0);
        var states = VisualStateManager.GetVisualStateGroups(templateRoot).SelectMany(group => group.States).Select(state => state.Name).ToList();

        Assert.Contains("PointerOverSelected", states);
        Assert.Contains("PressedSelected", states);
    }

    [TestMethod]
    public async Task Items_added_and_removed_after_loading_must_be_reflected_in_the_drop_down()
    {
        var page = await GroupedComboBoxPage.LoadAsync();
        var removed = page.Floors[0];
        var added = new Floor("East", "E2");

        page.Groups[1].Add(added);
        page.Groups[0].Remove(removed);
        await page.SetDropDownOpenAsync(true);

        var texts = TextsOf(page);
        Assert.Contains("E2", texts);
        Assert.DoesNotContain("N1", texts);
    }

    [TestMethod]
    public async Task Items_added_and_removed_while_open_must_be_reflected_in_the_drop_down()
    {
        var page = await GroupedComboBoxPage.LoadAsync();
        await page.SetDropDownOpenAsync(true);
        var removed = page.Floors[0];
        var added = new Floor("East", "E2");

        page.Groups[1].Add(added);
        page.Groups[0].Remove(removed);
        await UIHelper.WaitForIdle();

        Assert.IsTrue(page.Box.IsDropDownOpen, "Changing the items closed the drop-down.");
        // WinUI can be idle before it lays out the new containers
        page.DropDown.UpdateLayout();
        var texts = TextsOf(page);
        Assert.Contains("E2", texts);
        Assert.DoesNotContain("N1", texts);
    }

    [TestMethod]
    public async Task Changes_of_a_later_group_must_keep_every_container_at_its_item()
    {
        var page = await GroupedComboBoxPage.LoadAsync();
        await page.SetDropDownOpenAsync(true);
        await page.SetDropDownOpenAsync(false);

        page.Groups[1].Add(new Floor("East", "E2"));
        page.Groups[1].RemoveAt(0);
        await UIHelper.WaitForIdle();
        await page.SetDropDownOpenAsync(true);
        page.DropDown.UpdateLayout();

        for (var index = 0; index < page.Box.Items.Count; index++)
        {
            var container = page.Box.ContainerFromIndex(index) as ContentControl;
            Assert.AreSame(page.Box.Items[index], container?.Content, $"The container {index} shows another item.");
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Removing_the_selected_item_must_clear_the_selection_and_its_display(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        var selected = page.Floors[0];
        page.Box.SelectedItem = selected;
        await UIHelper.WaitForIdle();

        page.Groups[0].Remove(selected);
        await UIHelper.WaitForIdle();

        Assert.IsNull(page.Box.SelectedItem, "The removed item is still selected.");
        Assert.AreEqual(string.Empty, page.DisplayedText(), "The removed item's text is still displayed.");
        Assert.IsTrue(page.IsPlaceholderShown(), "The placeholder did not return after removing the selection.");
    }

    /// <summary>
    /// The base class of WinUI moves the focus of the box on to the group that had it and does not expect that the source has no groups any more.
    /// </summary>
    [TestMethod]
    [DataRow(true, true)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(false, false)]
    public async Task Open_box_whose_groups_are_gone_must_close_and_show_the_items_of_the_next_source(bool isEditable, bool isSourceNull)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable, configure: box => box.SelectedIndex = 1);
        await page.FocusBoxAsync();
        await page.SetDropDownOpenAsync(true);
        Assert.AreEqual(page.Floors[1], page.FocusedItem, "The open drop-down does not have the focus.");
        string[] next = ["One", "Two"];

        page.Box.ItemsSource = isSourceNull ? null : next;
        await UIHelper.WaitForIdle();
        Assert.IsNull(page.Box.SelectedItem, "The item of the former source is still selected.");
        await page.SetDropDownOpenAsync(false);
        Assert.IsFalse(page.Popup.IsOpen, "The drop-down did not close.");
        Assert.AreSame(page.FocusTarget, page.Focused);

        page.Box.ItemsSource = next;
        await page.SetDropDownOpenAsync(true);
        Assert.AreEqual("One", page.FocusedItem);
    }

    [TestMethod]
    public async Task Clicking_the_field_of_a_box_that_is_not_editable_must_open_the_drop_down()
    {
        var pointer = TestInput.RequirePointer();
        var page = await GroupedComboBoxPage.LoadAsync();
        try
        {
            pointer.Tap(page.Field);
            await UIHelper.WaitForIdle();

            Assert.IsTrue(page.Box.IsDropDownOpen);
        }
        finally
        {
            pointer.CleanupPointers();
        }
    }

    [TestMethod]
    public async Task Clicking_the_focus_mark_of_a_box_that_is_not_editable_must_open_the_drop_down()
    {
        var pointer = TestInput.RequirePointer();
        var page = await GroupedComboBoxPage.LoadAsync();
        await page.FocusBoxAsync();
        var mark = UIHelper.GetChild<Rectangle>("FocusedLine", page.Box);
        Assert.AreEqual(Visibility.Visible, mark.Visibility, "The focused box shows no mark.");
        try
        {
            pointer.Tap(mark);
            await UIHelper.WaitForIdle();

            Assert.IsTrue(page.Box.IsDropDownOpen);
        }
        finally
        {
            pointer.CleanupPointers();
        }
    }

    [TestMethod]
    public async Task Clicking_the_drop_down_button_must_open_and_close_the_drop_down()
    {
        var pointer = TestInput.RequirePointer();
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true);
        var button = TestInput.CenterOf(page.DropDownButton);
        try
        {
            pointer.TapCoordinates(button);
            await UIHelper.WaitForIdle();
            Assert.IsTrue(page.Box.IsDropDownOpen);

            pointer.TapCoordinates(button);
            await UIHelper.WaitForIdle();
            Assert.IsFalse(page.Box.IsDropDownOpen, "The click that dismissed the drop-down opened it again.");
        }
        finally
        {
            pointer.CleanupPointers();
        }
    }

    [TestMethod]
    public async Task Drop_down_button_must_be_clickable_outside_its_glyph()
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true);
        var button = page.DropDownButton;
        var corner = button.TransformToVisual(null).TransformPoint(new Point(2, 2));
#if WINDOWS
        // The Windows head cannot inject pointer input, but its hit test says where a click would go
        DependencyObject? element = VisualTreeHelper.FindElementsInHostCoordinates(corner, page.Panel).FirstOrDefault();
        while (element is not null && !ReferenceEquals(element, button)) element = VisualTreeHelper.GetParent(element);

        Assert.IsNotNull(element, "A click at the corner of the button does not reach it.");
#else
        var pointer = TestInput.RequirePointer();
        try
        {
            pointer.TapCoordinates(corner);
            await UIHelper.WaitForIdle();

            Assert.IsTrue(page.Box.IsDropDownOpen, "A click at the corner of the button did not reach it.");
        }
        finally
        {
            pointer.CleanupPointers();
        }
#endif
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Clicking_outside_must_close_the_drop_down_and_keep_the_selection(bool isEditable)
    {
        var pointer = TestInput.RequirePointer();
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        page.Box.SelectedItem = page.Floors[1];
        await page.SetDropDownOpenAsync(true);
        try
        {
            pointer.TapCoordinates(OutsideOf(page));
            await UIHelper.WaitForIdle();

            Assert.IsFalse(page.Popup.IsOpen);
            Assert.IsFalse(page.Box.IsDropDownOpen, "The box still reports a drop-down that the click outside closed.");
            Assert.AreEqual(page.Floors[1], page.Box.SelectedItem);
        }
        finally
        {
            pointer.CleanupPointers();
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Clicking_an_item_must_select_it_once_and_close_the_drop_down(bool isEditable)
    {
        var pointer = TestInput.RequirePointer();
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        var selections = CollectSelections(page.Box);
        await page.SetDropDownOpenAsync(true);
        try
        {
            pointer.Tap(page.ContainerOf(page.Floors[7]));
            await UIHelper.WaitForIdle();

            Assert.AreEqual(page.Floors[7], page.Box.SelectedItem);
            Assert.AreEqual(page.Floors[7], Assert.ContainsSingle(selections));
            Assert.AreEqual("S2", page.DisplayedText());
            Assert.IsFalse(page.Box.IsDropDownOpen);
        }
        finally
        {
            pointer.CleanupPointers();
        }
    }

    [TestMethod]
    public async Task Clicking_the_selected_item_must_close_the_drop_down_and_keep_the_selection()
    {
        var pointer = TestInput.RequirePointer();
        var page = await GroupedComboBoxPage.LoadAsync();
        page.Box.SelectedItem = page.Floors[1];
        await page.SetDropDownOpenAsync(true);
        try
        {
            pointer.Tap(page.ContainerOf(page.Floors[1]));
            await UIHelper.WaitForIdle();

            Assert.AreEqual(page.Floors[1], page.Box.SelectedItem);
            Assert.IsFalse(page.Box.IsDropDownOpen);
        }
        finally
        {
            pointer.CleanupPointers();
        }
    }

    [TestMethod]
    public async Task Selecting_from_code_must_leave_an_open_drop_down_open()
    {
        var page = await GroupedComboBoxPage.LoadAsync();
        await page.SetDropDownOpenAsync(true);

        page.Box.SelectedItem = page.Floors[4];
        await UIHelper.WaitForIdle();

        Assert.AreEqual(page.Floors[4], page.Box.SelectedItem);
        Assert.IsTrue(page.Box.IsDropDownOpen);
        Assert.IsTrue(page.ContainerOf(page.Floors[4]).IsSelected);
    }

    [TestMethod]
    public async Task Typing_the_text_of_an_item_must_select_it_whatever_the_case()
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true);
        var selections = CollectSelections(page.Box);

        page.TextBox.Text = "s3";
        await UIHelper.WaitForIdle();

        Assert.AreEqual(page.Floors[8], page.Box.SelectedItem);
        Assert.AreEqual(page.Floors[8], Assert.ContainsSingle(selections));
        Assert.AreEqual("s3", page.TextBox.Text, "The box rewrote the text while the user types.");
    }

    [TestMethod]
    public async Task Typing_a_text_of_no_item_must_clear_the_selection_and_keep_the_text()
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true);
        page.Box.SelectedItem = page.Floors[0];
        await UIHelper.WaitForIdle();

        page.TextBox.Text = "Roof";
        await UIHelper.WaitForIdle();

        Assert.IsNull(page.Box.SelectedItem);
        Assert.AreEqual("Roof", page.TextBox.Text);
        Assert.IsFalse(page.IsPlaceholderShown(), "The placeholder covers the typed text.");
    }

    [TestMethod]
    public async Task Typing_on_after_a_match_must_append_to_the_text()
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true, groups: [new FloorGroup("North", "N1", "N10")]);
        await page.FocusBoxAsync();

        await page.TypeAsync("n10");

        Assert.AreEqual("n10", page.TextBox.Text);
        Assert.AreEqual(page.Floors[1], page.Box.SelectedItem);
    }

    [TestMethod]
    public async Task Typing_after_a_selection_must_go_on_at_the_end_of_its_text()
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true, groups: [new FloorGroup("North", "N1", "N10")]);
        await page.FocusBoxAsync();
        page.Box.SelectedItem = page.Floors[0];
        await UIHelper.WaitForIdle();

        await page.TypeAsync("0");

        Assert.AreEqual("N10", page.TextBox.Text);
        Assert.AreEqual(page.Floors[1], page.Box.SelectedItem);
    }

    [TestMethod]
    public async Task Typing_the_text_of_a_disabled_item_must_not_select_it()
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true);
        await page.DisableItemsAsync("S3");

        page.TextBox.Text = "s3";
        await UIHelper.WaitForIdle();

        Assert.IsNull(page.Box.SelectedItem);
    }

    [TestMethod]
    public async Task Typing_the_text_of_a_collapsed_item_must_not_select_it()
    {
        GroupedComboBoxItem[] items = [new() { Content = "One" }, new() { Content = "Two", Visibility = Visibility.Collapsed }];
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true, configure: box => box.ItemsSource = items);

        page.TextBox.Text = "Two";
        await UIHelper.WaitForIdle();

        Assert.IsNull(page.Box.SelectedItem);
    }

    [TestMethod]
    public async Task Selecting_the_second_of_two_items_with_the_same_text_must_keep_the_second_one_selected()
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true, groups: [new FloorGroup("North", "1", "2"), new FloorGroup("South", "1", "2")]);

        page.Box.SelectedItem = page.Floors[3];
        await UIHelper.WaitForIdle();

        Assert.AreEqual(page.Floors[3], page.Box.SelectedItem);
        Assert.AreEqual("2", page.TextBox.Text);
    }

    [TestMethod]
    public async Task Unloading_the_box_must_close_the_drop_down()
    {
        var page = await GroupedComboBoxPage.LoadAsync();
        await page.SetDropDownOpenAsync(true);
        var popup = page.Popup;

        page.Panel.Children.Remove(page.Box);
        await UIHelper.WaitForIdle();

        Assert.IsFalse(popup.IsOpen);
        Assert.IsFalse(page.Box.IsDropDownOpen);
    }

    [TestMethod]
    public async Task Disabling_the_box_must_close_the_drop_down()
    {
        var page = await GroupedComboBoxPage.LoadAsync();
        await page.SetDropDownOpenAsync(true);

        page.Box.IsEnabled = false;
        await UIHelper.WaitForIdle();

        Assert.IsFalse(page.Popup.IsOpen);
        Assert.IsFalse(page.Box.IsDropDownOpen);
    }

    [TestMethod]
    public async Task Clicking_a_disabled_box_must_not_open_the_drop_down()
    {
        var pointer = TestInput.RequirePointer();
        var page = await GroupedComboBoxPage.LoadAsync(configure: box => box.IsEnabled = false);
        try
        {
            pointer.Tap(page.Field);
            await UIHelper.WaitForIdle();

            Assert.IsFalse(page.Box.IsDropDownOpen);
        }
        finally
        {
            pointer.CleanupPointers();
        }
    }

    [TestMethod]
    public async Task Replacing_the_template_must_hook_up_the_new_parts_and_unhook_the_old_ones()
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true);
        page.Box.SelectedItem = page.Floors[0];
        await UIHelper.WaitForIdle();
        var oldTextBox = page.TextBox;

        var newTextBox = await page.Box.ReplaceTemplateAsync(oldTextBox);
        Assert.AreEqual("N1", newTextBox.Text, "The new template does not show the selection.");

        oldTextBox.Text = "N2";
        await UIHelper.WaitForIdle();
        Assert.AreEqual(page.Floors[0], page.Box.SelectedItem, "The text box of the old template still selects.");

        newTextBox.Text = "N3";
        await UIHelper.WaitForIdle();
        Assert.AreEqual(page.Floors[2], page.Box.SelectedItem, "The text box of the new template does not select.");

        await page.ToggleWithButtonAsync();
        Assert.IsTrue(page.Popup.IsOpen, "The button of the new template does not open the drop-down.");
    }

    [TestMethod]
    [DataRow(true, 0)]
    [DataRow(true, 1)]
    [DataRow(false, 0)]
    [DataRow(false, 1)]
    public async Task Ctrl_click_on_an_item_must_select_it(bool grouped, int clicked)
    {
        var page = await GroupedComboBoxPage.LoadAsync(configure: box =>
        {
            if (!grouped) box.ItemsSource = new[] { "N1", "N2", "N3" };
            box.SelectedIndex = 0;
        });
        await page.SetDropDownOpenAsync(true);

        await TestInput.HoldAsync(page.Root, VirtualKey.Control, VirtualKeyModifiers.Control, async () =>
        {
            TestInput.Click(page.Box, clicked, VirtualKeyModifiers.Control);
            await UIHelper.WaitForIdle();
        });

        Assert.IsFalse(page.Box.IsDropDownOpen);
        Assert.AreEqual(clicked, page.Box.SelectedIndex);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Header_and_field_must_share_the_height_of_the_box(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable, configure: box =>
        {
            box.Height = 80;
            box.Header = "Floor";
        });

        var field = UIHelper.GetChild<Grid>("MainGrid", page.Box);

        var bottom = field.TransformToVisual(page.Box).TransformPoint(new Point(0, field.ActualHeight)).Y;
        Assert.AreEqual(80, bottom, delta: 0.5, "The header and the field do not fill the height of the box.");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Field_must_have_the_FontSize_of_the_box(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable, configure: box =>
        {
            box.FontSize = 20;
            box.SelectedIndex = 0;
        });

        page.Box.UpdateLayout();
        var size = isEditable ? page.TextBox.FontSize : UIHelper.GetChildren<TextBlock>(page.Field).Single().FontSize;

        Assert.AreEqual(20, size);
    }

    [TestMethod]
    public async Task Accepting_an_item_with_a_line_break_in_its_text_must_keep_it_selected()
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true, groups: [new FloorGroup("North", "North", "North\nAnnex")]);
        await page.OpenWithKeyboardAsync();
        await page.FocusItemAsync(page.Floors[1]);

        await page.PressAsync(VirtualKey.Enter);

        Assert.AreEqual(page.Floors[1], page.Box.SelectedItem);
    }

    [TestMethod]
    public async Task Ctrl_click_must_select_the_clicked_item_after_the_items_before_it_changed()
    {
        ObservableCollection<string> items = ["N1", "N2", "N3"];
        var page = await GroupedComboBoxPage.LoadAsync(configure: box => box.ItemsSource = items);
        await page.SetDropDownOpenAsync(true);

        await TestInput.HoldAsync(page.Root, VirtualKey.Control, VirtualKeyModifiers.Control, async () =>
        {
            TestInput.Click(page.Box, 1, VirtualKeyModifiers.Control);
            // The box accepts the clicked item later
            items.RemoveAt(0);
            await UIHelper.WaitForIdle();
        });

        Assert.AreEqual("N2", page.Box.SelectedItem);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Drop_down_of_a_box_without_a_Width_must_be_as_wide_as_the_box(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable, configure: box =>
        {
            box.Width = double.NaN;
            box.MinWidth = 640;
        });

        await page.SetDropDownOpenAsync(true);
        Assert.AreEqual(640, page.Box.ActualWidth, 1);
        Assert.AreEqual(640, page.DropDown.ActualWidth, 1);

        page.Box.MinWidth = 700;
        page.Box.UpdateLayout();
        await UIHelper.WaitForIdle();
        Assert.AreEqual(700, page.Box.ActualWidth, 1);
        Assert.AreEqual(700, page.DropDown.ActualWidth, 1);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Open_drop_down_must_leave_a_gap_below_the_field(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable);
        await page.FocusBoxAsync();

        await page.SetDropDownOpenAsync(true);

        var field = UIHelper.GetChild<Grid>("MainGrid", page.Box);
        var fieldBottom = field.TransformToVisual(null).TransformPoint(new Point(0, field.ActualHeight)).Y;
        var dropDownTop = page.DropDown.TransformToVisual(null).TransformPoint(new Point(0, 0)).Y;
        Assert.AreEqual(2, dropDownTop - fieldBottom, 0.6, "The gap between the field and the drop-down is wrong.");
    }

    [TestMethod]
    [DataRow(200, 5)]
    [DataRow(200, 30)]
    [DataRow(700, 30)]
    public async Task Focus_rectangle_of_every_item_must_fit_into_the_drop_down(double width, int itemsPerGroup)
    {
        FloorGroup CreateGroup(string key) => new(key, [.. Enumerable.Range(1, itemsPerGroup).Select(number => $"{key}{number}")]);
        var page = await GroupedComboBoxPage.LoadAsync(configure: box => box.Width = width, groups: [CreateGroup("A"), CreateGroup("B"), CreateGroup("C")]);
        await page.SetDropDownOpenAsync(true);

        var scroller = UIHelper.GetChild<ScrollViewer>("ScrollViewer", page.DropDown);
        Assert.HasCount(3, page.Columns());
        foreach (var floor in page.Floors)
        {
            var container = page.ContainerOf(floor);
            var bounds = container.TransformToVisual(scroller).TransformBounds(new Rect(0, 0, container.ActualWidth, container.ActualHeight));
            Assert.IsGreaterThanOrEqualTo(0, bounds.Left + container.FocusVisualMargin.Left, $"The focus rectangle of {floor} is cut off at the left.");
            Assert.IsLessThanOrEqualTo(scroller.ActualWidth, bounds.Right - container.FocusVisualMargin.Right, $"The focus rectangle of {floor} is cut off at the right.");
            Assert.IsLessThanOrEqualTo(scroller.ActualWidth - (double)Application.Current.Resources["ScrollBarSize"], bounds.Right, $"{floor} lies under the scroll bar.");
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Drop_down_must_open_at_the_bottom_of_the_field_of_a_tall_box(bool isEditable)
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable, configure: box =>
        {
            box.Height = 80;
            box.Header = "Floor";
        });

        await page.SetDropDownOpenAsync(true);

        var field = UIHelper.GetChild<Grid>("MainGrid", page.Box);
        var fieldBottom = field.TransformToVisual(null).TransformPoint(new Point(0, field.ActualHeight)).Y;
        var dropDownTop = page.DropDown.TransformToVisual(null).TransformPoint(new Point(0, 0)).Y;
        Assert.AreEqual(fieldBottom, dropDownTop, 3.5);
    }

    [TestMethod]
    public async Task Text_box_must_be_named_after_the_header_unless_the_app_names_the_box()
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true, configure: box => box.Header = "Floor");
        var peer = FrameworkElementAutomationPeer.CreatePeerForElement(page.TextBox)!;
        Assert.AreEqual("Floor", peer.GetName());

        page.Box.Header = "Room";
        Assert.AreEqual("Room", peer.GetName());

        AutomationProperties.SetName(page.Box, "Chosen room");
        Assert.AreEqual("Chosen room", peer.GetName());

        AutomationProperties.SetName(page.Box, string.Empty);
        Assert.AreEqual("Room", peer.GetName());
    }

    [TestMethod]
    public async Task Text_box_must_follow_the_text_of_a_TextBlock_header()
    {
        var header = new TextBlock { Text = "Floor" };
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true, configure: box => box.Header = header);
        var peer = FrameworkElementAutomationPeer.CreatePeerForElement(page.TextBox)!;

        header.Text = "Room";
        Assert.AreEqual("Room", peer.GetName());

        var replacement = new TextBlock { Text = "Hall" };
        page.Box.Header = replacement;
        replacement.Text = "Desk";
        Assert.AreEqual("Desk", peer.GetName());
    }

    [TestMethod]
    public async Task Ctrl_click_must_select_the_clicked_one_of_equal_items_after_the_items_before_it_changed()
    {
        ObservableCollection<Floor> items = [new("North", "N1"), new("North", "N1"), new("North", "N1")];
        var second = items[1];
        var page = await GroupedComboBoxPage.LoadAsync(configure: box => box.ItemsSource = items);
        await page.SetDropDownOpenAsync(true);
        // A click focuses the container of the item before it reports it
        ((Control)page.Box.ContainerFromIndex(1)).Focus(FocusState.Pointer);
        await UIHelper.WaitForIdle();

        await TestInput.HoldAsync(page.Root, VirtualKey.Control, VirtualKeyModifiers.Control, async () =>
        {
            TestInput.Click(page.Box, 1, VirtualKeyModifiers.Control);
            // The box accepts the clicked item later
            items.RemoveAt(0);
            await UIHelper.WaitForIdle();
        });

        Assert.AreSame(second, page.Box.SelectedItem);
    }

    [TestMethod]
    public async Task Ctrl_click_on_an_item_that_is_gone_must_not_select_an_equal_one()
    {
        ObservableCollection<Floor> items = [new("North", "N1"), new("North", "N1"), new("East", "E1")];
        var page = await GroupedComboBoxPage.LoadAsync(configure: box => box.ItemsSource = items);
        await page.SetDropDownOpenAsync(true);
        // A click focuses the container of the item before it reports it
        ((Control)page.Box.ContainerFromIndex(1)).Focus(FocusState.Pointer);
        await UIHelper.WaitForIdle();

        await TestInput.HoldAsync(page.Root, VirtualKey.Control, VirtualKeyModifiers.Control, async () =>
        {
            TestInput.Click(page.Box, 1, VirtualKeyModifiers.Control);
            // The clicked item is gone before the box accepts it, and the app selects another one
            items.RemoveAt(1);
            page.Box.SelectedItem = items[1];
            await UIHelper.WaitForIdle();
        });

        Assert.AreSame(items[1], page.Box.SelectedItem);
    }

    [TestMethod]
    public async Task Drop_down_button_must_have_a_name_for_screen_readers()
    {
        var page = await GroupedComboBoxPage.LoadAsync();

        var peer = FrameworkElementAutomationPeer.CreatePeerForElement(page.DropDownButton)!;

        Assert.AreEqual("Toggle drop-down", peer.GetName());
    }

    private static List<string> TextsOf(GroupedComboBoxPage page) => [.. UIHelper.GetChildren<TextBlock>(page.DropDown).Select(block => block.Text)];

    private static double LeftOf(UIElement element, UIElement ancestor) => element.TransformToVisual(ancestor).TransformPoint(default).X;

    private static List<object?> CollectSelections(GroupedComboBox box)
    {
        var selections = new List<object?>();
        box.SelectionChanged += (_, _) => selections.Add(box.SelectedItem);
        return selections;
    }

    /// <summary>
    /// A point of the page that neither the box nor its drop-down covers.
    /// </summary>
    private static Point OutsideOf(GroupedComboBoxPage page)
    {
        var origin = page.Before.TransformToVisual(null).TransformPoint(default);
        return new Point(origin.X - 20, origin.Y);
    }
}
