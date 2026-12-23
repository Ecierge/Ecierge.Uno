namespace Ecierge.Uno.App.RuntimeTests;

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading.Tasks;

using Ecierge.Uno.Controls;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using global::Uno.UI.RuntimeTests;

/// <summary>
/// The text of the items of <see cref="GroupedComboBox"/> with <see cref="Microsoft.UI.Xaml.Controls.ItemsControl.DisplayMemberPath"/>, and how the box finds an item by the typed text while its items change.
/// </summary>
[TestClass]
[RunsOnUIThread]
public sealed class GroupedComboBoxLookupTests
{
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task DisplayMemberPath_must_give_the_text_of_the_selection(bool isEditable)
    {
        var page = await LoadByBuildingAsync(isEditable);

        page.Box.SelectedItem = page.Floors[5];
        await UIHelper.WaitForIdle();

        Assert.AreEqual("East", page.DisplayedText());
        Assert.AreEqual(page.Floors[5], page.Box.SelectedItem);
    }

    [TestMethod]
    public async Task TextMemberPath_must_give_the_text_of_an_editable_box_with_an_ItemTemplate()
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true, configure: box =>
        {
            box.ItemTemplate = GroupedComboBoxPage.TextTemplate(nameof(Floor.Name));
            box.TextMemberPath = nameof(Floor.Building);
        });

        page.Box.SelectedItem = page.Floors[5];
        await UIHelper.WaitForIdle();
        Assert.AreEqual("East", page.TextBox.Text);

        await EnterAsync(page, "South");
        Assert.AreEqual(page.Floors[6], page.Box.SelectedItem);
    }

    [TestMethod]
    public async Task Typed_text_must_select_the_item_whose_display_member_is_equal_ignoring_case()
    {
        var page = await LoadByBuildingAsync();

        await EnterAsync(page, "eAST");

        Assert.AreEqual(page.Floors[5], page.Box.SelectedItem);
        Assert.AreEqual("eAST", page.TextBox.Text, "The typed text changed.");
    }

    [TestMethod]
    public async Task Typed_text_of_several_items_must_select_the_first_of_them()
    {
        var page = await LoadByBuildingAsync();

        await EnterAsync(page, "North");

        Assert.AreEqual(page.Floors[0], page.Box.SelectedItem);
    }

    [TestMethod]
    public async Task Selected_item_must_stay_selected_when_another_item_has_the_same_text()
    {
        var page = await LoadByBuildingAsync();

        page.Box.SelectedItem = page.Floors[2];
        await UIHelper.WaitForIdle();

        Assert.AreEqual("North", page.TextBox.Text);
        Assert.AreEqual(page.Floors[2], page.Box.SelectedItem, "The text of the selected item selected another item.");
    }

    [TestMethod]
    public async Task Removing_an_item_must_leave_the_other_items_with_its_text_to_be_found()
    {
        var page = await LoadByBuildingAsync();
        var next = page.Floors[1];

        page.Groups[0].RemoveAt(0);
        await EnterAsync(page, "North");

        Assert.AreEqual(next, page.Box.SelectedItem);
    }

    [TestMethod]
    public async Task Changed_DisplayMemberPath_must_change_the_shown_and_the_searched_text()
    {
        var page = await LoadByBuildingAsync();
        page.Box.SelectedItem = page.Floors[5];
        await UIHelper.WaitForIdle();

        page.Box.DisplayMemberPath = nameof(Floor.Name);
        await UIHelper.WaitForIdle();
        Assert.AreEqual("E1", page.TextBox.Text);
        Assert.AreEqual(page.Floors[5], page.Box.SelectedItem);

        await EnterAsync(page, "S2");
        Assert.AreEqual(page.Floors[7], page.Box.SelectedItem);

        await EnterAsync(page, "East");
        Assert.IsNull(page.Box.SelectedItem, "The box found an item by its former text.");
    }

    [TestMethod]
    public async Task Typed_text_must_find_an_added_item_and_not_a_removed_one()
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true);
        var added = new Floor("East", "E2");

        page.Groups[1].Add(added);
        await EnterAsync(page, "E2");
        Assert.AreEqual(added, page.Box.SelectedItem);

        page.Groups[1].Remove(added);
        await EnterAsync(page, string.Empty);
        await EnterAsync(page, "E2");
        Assert.IsNull(page.Box.SelectedItem);
    }

    [TestMethod]
    public async Task Typed_text_must_find_an_item_of_a_replaced_source()
    {
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true);
        List<Floor> floors = [new("West", "W1"), new("West", "W2")];

        page.Box.ItemsSource = floors;
        await EnterAsync(page, "W2");
        Assert.AreEqual(floors[1], page.Box.SelectedItem);

        await EnterAsync(page, "N1");
        Assert.IsNull(page.Box.SelectedItem);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Typed_text_must_follow_an_item_that_is_renamed_while_the_text_box_has_the_focus(bool notifies)
    {
        var room = new Room("Hall", notifies);
        List<Room> rooms = [room, new("Attic", notifies)];
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true, configure: box => box.ItemsSource = rooms);
        await page.FocusBoxAsync();
        await EnterAsync(page, "Hall");
        Assert.AreSame(room, page.Box.SelectedItem);

        room.Name = "Lobby";
        await EnterAsync(page, string.Empty);
        await EnterAsync(page, "Hall");
        Assert.IsNull(page.Box.SelectedItem, "The box found the item by its former text.");

        // The search by the former text noticed that it is out of date and read the texts again, so the new one is found even when the item reported nothing
        await EnterAsync(page, "Lobby");
        Assert.AreSame(room, page.Box.SelectedItem);
    }

    [TestMethod]
    public async Task Item_that_is_renamed_without_a_notification_must_be_found_when_the_box_gets_the_focus_again()
    {
        var room = new Room("Hall", notifies: false);
        List<Room> rooms = [room, new("Attic", notifies: false)];
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true, configure: box => box.ItemsSource = rooms);
        await page.FocusBoxAsync();
        await EnterAsync(page, "Attic");
        Assert.AreSame(rooms[1], page.Box.SelectedItem);

        room.Name = "Lobby";
        await EnterAsync(page, "Lobby");
        Assert.IsNull(page.Box.SelectedItem, "The box read the texts of all items again for a text that it does not know.");

        page.Before.Focus(FocusState.Keyboard);
        await UIHelper.WaitForIdle();
        await page.FocusBoxAsync();
        await EnterAsync(page, string.Empty);
        await EnterAsync(page, "Lobby");
        Assert.AreSame(room, page.Box.SelectedItem);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Typed_text_must_not_select_a_disabled_item_that_is_equal_to_an_enabled_one(bool isDisabledFirst)
    {
        List<Desk> desks = [new(1, "Window"), new(1, "Door")];
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true, configure: box => box.ItemsSource = desks);
        await page.SetDropDownOpenAsync(true);
        var disabled = isDisabledFirst ? 0 : 1;
        ((Control)page.Box.ContainerFromIndex(disabled)).IsEnabled = false;
        await page.SetDropDownOpenAsync(false);

        await EnterAsync(page, desks[disabled].Name);

        Assert.IsNull(page.Box.SelectedItem);
    }

    [TestMethod]
    public async Task DisplayMemberPath_must_give_the_text_of_an_item_that_is_its_own_container()
    {
        GroupedComboBoxItem[] rows = [new() { Content = new Floor("East", "E1") }, new() { Content = new Floor("West", "W1") }];
        var page = await GroupedComboBoxPage.LoadAsync(configure: box =>
        {
            box.ItemsSource = rows;
            box.DisplayMemberPath = nameof(Floor.Building);
        });

        page.Box.SelectedItem = rows[1];
        await UIHelper.WaitForIdle();

        Assert.AreEqual("West", page.DisplayedText());
    }

    [TestMethod]
    public async Task Text_of_a_closed_box_must_follow_the_selected_item_that_is_renamed()
    {
        var room = new Room("Hall", notifies: true);
        List<Room> rooms = [room];
        var page = await GroupedComboBoxPage.LoadAsync(configure: box =>
        {
            box.ItemsSource = rooms;
            box.DisplayMemberPath = nameof(Room.Name);
        });
        page.Box.SelectedItem = room;
        await UIHelper.WaitForIdle();
        Assert.AreEqual("Hall", page.DisplayedText());

        room.Name = "Lobby";
        await UIHelper.WaitForIdle();

        Assert.AreEqual("Lobby", page.DisplayedText());
    }

    [TestMethod]
    public async Task Typed_text_must_find_an_item_that_is_renamed_while_the_texts_are_read()
    {
        var room = new Room("Hall", notifies: true);
        object[] items = [room, new Renamer(room, "Lobby")];
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true, configure: box => box.ItemsSource = items);
        await page.FocusBoxAsync();

        await EnterAsync(page, "Lobby");

        Assert.AreSame(room, page.Box.SelectedItem);
    }

    [TestMethod]
    public async Task Typed_text_must_follow_the_content_of_a_row_that_is_renamed()
    {
        var room = new Room("Hall", notifies: true);
        GroupedComboBoxItem[] rows = [new() { Content = room }];
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true, configure: box =>
        {
            box.ItemsSource = rows;
            box.DisplayMemberPath = nameof(Room.Name);
        });
        await page.FocusBoxAsync();
        await EnterAsync(page, "Hall");

        room.Name = "Lobby";
        await EnterAsync(page, string.Empty);
        await EnterAsync(page, "Lobby");

        Assert.AreSame(rows[0], page.Box.SelectedItem);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Typed_text_must_follow_a_TextBlock_item_that_is_renamed(bool isRow)
    {
        var block = new TextBlock { Text = "Two" };
        object[] items = isRow
            ? [new GroupedComboBoxItem { Content = new TextBlock { Text = "One" } }, new GroupedComboBoxItem { Content = block }]
            : [new TextBlock { Text = "One" }, block];
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true, configure: box => box.ItemsSource = items);
        await page.FocusBoxAsync();
        await EnterAsync(page, "Nothing");

        block.Text = "Three";
        await EnterAsync(page, "Three");

        Assert.AreSame(items[1], page.Box.SelectedItem);
    }

    [TestMethod]
    public async Task Text_of_a_closed_box_must_follow_a_step_of_the_DisplayMemberPath_of_the_selected_item()
    {
        var room = new Room("Hall", notifies: true);
        Booking[] bookings = [new(room)];
        var page = await LoadBookingsAsync(bookings);
        page.Box.SelectedItem = bookings[0];
        await UIHelper.WaitForIdle();
        Assert.AreEqual("Hall", page.DisplayedText());

        room.Name = "Lobby";
        await UIHelper.WaitForIdle();

        Assert.AreEqual("Lobby", page.DisplayedText());
    }

    [TestMethod]
    public async Task Typed_text_must_follow_a_step_of_the_DisplayMemberPath_of_an_item()
    {
        var room = new Room("Hall", notifies: true);
        Booking[] bookings = [new(room)];
        var page = await LoadBookingsAsync(bookings, isEditable: true);
        await page.FocusBoxAsync();
        await EnterAsync(page, "Hall");

        room.Name = "Lobby";
        await EnterAsync(page, string.Empty);
        await EnterAsync(page, "Lobby");

        Assert.AreSame(bookings[0], page.Box.SelectedItem);
    }

    [TestMethod]
    public async Task Text_box_must_follow_the_selected_item_that_is_renamed()
    {
        var room = new Room("Hall", notifies: true);
        List<Room> rooms = [room];
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true, configure: box =>
        {
            box.ItemsSource = rooms;
            box.DisplayMemberPath = nameof(Room.Name);
        });
        page.Box.SelectedItem = room;
        await UIHelper.WaitForIdle();

        room.Name = "Lobby";
        await UIHelper.WaitForIdle();

        Assert.AreEqual("Lobby", page.TextBox.Text);
    }

    [TestMethod]
    public async Task Typed_text_must_stay_when_the_item_that_it_selects_is_renamed()
    {
        var room = new Room("Hall", notifies: true);
        List<Room> rooms = [room];
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true, configure: box =>
        {
            box.ItemsSource = rooms;
            box.DisplayMemberPath = nameof(Room.Name);
        });
        await page.FocusBoxAsync();
        await EnterAsync(page, "hALL");
        Assert.AreSame(room, page.Box.SelectedItem);

        room.Name = "Lobby";
        await UIHelper.WaitForIdle();

        Assert.AreEqual("hALL", page.TextBox.Text);
    }

    [TestMethod]
    public async Task Text_box_of_a_box_loaded_again_must_keep_a_typed_text_and_update_its_own_one()
    {
        var room = new Room("Hall", notifies: true);
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true, configure: box => box.ItemsSource = new List<Room> { room });

        await EnterAsync(page, "Ha");
        await ReloadBoxAsync(page, () => { });
        Assert.AreEqual("Ha", page.TextBox.Text, "The typed text was lost.");

        page.Box.SelectedItem = room;
        await UIHelper.WaitForIdle();
        await ReloadBoxAsync(page, () => room.Name = "Lobby");

        Assert.AreEqual("Lobby", page.TextBox.Text);
    }

    [TestMethod]
    public async Task Field_without_a_template_must_follow_the_selected_item_that_is_renamed()
    {
        var room = new Room("Hall", notifies: true);
        var page = await GroupedComboBoxPage.LoadAsync(configure: box => box.ItemsSource = new List<Room> { room });
        page.Box.SelectedItem = room;
        await UIHelper.WaitForIdle();
        Assert.AreEqual("Hall", page.DisplayedText());

        room.Name = "Lobby";
        await UIHelper.WaitForIdle();

        Assert.AreEqual("Lobby", page.DisplayedText());
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Selected_row_must_show_the_content_that_replaces_its_content(bool isEditable)
    {
        GroupedComboBoxItem[] rows = [new() { Content = "Hall" }];
        var page = await GroupedComboBoxPage.LoadAsync(isEditable, configure: box => box.ItemsSource = rows);
        page.Box.SelectedItem = rows[0];
        await UIHelper.WaitForIdle();

        rows[0].Content = "Lobby";
        await UIHelper.WaitForIdle();

        Assert.AreEqual("Lobby", page.DisplayedText());
    }

    [TestMethod]
    public async Task Typed_text_must_find_a_row_by_the_content_that_replaces_its_content()
    {
        GroupedComboBoxItem[] rows = [new() { Content = "Hall" }, new() { Content = "Attic" }];
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true, configure: box => box.ItemsSource = rows);
        await page.FocusBoxAsync();
        await EnterAsync(page, "Hall");

        rows[1].Content = "Lobby";
        await EnterAsync(page, "Lobby");

        Assert.AreSame(rows[1], page.Box.SelectedItem);
    }

    [TestMethod]
    public async Task Text_of_a_closed_box_must_follow_an_item_of_a_collection_on_the_DisplayMemberPath()
    {
        var wing = new Wing(new Room("Hall", notifies: true));
        var page = await LoadWingAsync(wing);
        page.Box.SelectedItem = wing;
        await UIHelper.WaitForIdle();
        Assert.AreEqual("Hall", page.DisplayedText());

        wing.Rooms[0] = new Room("Lobby", notifies: true);
        await UIHelper.WaitForIdle();

        Assert.AreEqual("Lobby", page.DisplayedText());
    }

    [TestMethod]
    public async Task Typed_text_must_follow_an_item_of_a_collection_on_the_DisplayMemberPath()
    {
        var wing = new Wing(new Room("Hall", notifies: true));
        var page = await LoadWingAsync(wing, isEditable: true);
        await page.FocusBoxAsync();
        await EnterAsync(page, "Hall");

        wing.Rooms[0] = new Room("Lobby", notifies: true);
        await EnterAsync(page, string.Empty);
        await EnterAsync(page, "Lobby");

        Assert.AreSame(wing, page.Box.SelectedItem);
    }

    [TestMethod]
    public async Task Text_box_must_follow_an_attached_property_on_the_DisplayMemberPath()
    {
        var room = new Room("Hall", notifies: true);
        Border[] items = [new() { Tag = room }];
        var page = await GroupedComboBoxPage.LoadAsync(isEditable: true, configure: box =>
        {
            box.ItemsSource = items;
            box.DisplayMemberPath = "(FrameworkElement.Tag).Name";
        });
        page.Box.SelectedItem = items[0];
        await UIHelper.WaitForIdle();
        Assert.AreEqual("Hall", page.TextBox.Text);

        room.Name = "Lobby";
        await UIHelper.WaitForIdle();

        Assert.AreEqual("Lobby", page.TextBox.Text);
    }

    private static Task<GroupedComboBoxPage> LoadWingAsync(Wing wing, bool isEditable = false) =>
        GroupedComboBoxPage.LoadAsync(isEditable, configure: box =>
        {
            box.ItemsSource = new List<Wing> { wing };
            box.DisplayMemberPath = $"{nameof(Wing.Rooms)}[0].{nameof(Room.Name)}";
        });

    /// <summary>
    /// Takes the box out of the page, makes the change and puts it back.
    /// </summary>
    private static async Task ReloadBoxAsync(GroupedComboBoxPage page, Action change)
    {
        var index = page.Panel.Children.IndexOf(page.Box);
        page.Panel.Children.RemoveAt(index);
        await UIHelper.WaitForIdle();
        change();
        // WinUI raises Loaded after a layout pass, which can come after the dispatcher gets idle. The handler of the box runs before this one
        var loaded = new TaskCompletionSource();
        void OnLoaded(object sender, RoutedEventArgs e) => loaded.TrySetResult();
        page.Box.Loaded += OnLoaded;
        page.Panel.Children.Insert(index, page.Box);
        await loaded.Task;
        page.Box.Loaded -= OnLoaded;
        await UIHelper.WaitForIdle();
    }

    private static Task<GroupedComboBoxPage> LoadBookingsAsync(Booking[] bookings, bool isEditable = false) =>
        GroupedComboBoxPage.LoadAsync(isEditable, configure: box =>
        {
            box.ItemsSource = bookings;
            box.DisplayMemberPath = $"{nameof(Booking.Room)}.{nameof(Room.Name)}";
        });

    private static Task<GroupedComboBoxPage> LoadByBuildingAsync(bool isEditable = true) =>
        GroupedComboBoxPage.LoadAsync(isEditable, configure: box => box.DisplayMemberPath = nameof(Floor.Building));

    /// <summary>
    /// Replaces the text of the text box, as a user who types or pastes it does.
    /// </summary>
    private static async Task EnterAsync(GroupedComboBoxPage page, string text)
    {
        page.TextBox.Text = text;
        await UIHelper.WaitForIdle();
    }
}

/// <summary>
/// An item whose name can change, with a notification or without one.
/// </summary>
internal sealed partial class Room(string name, bool notifies) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name
    {
        get => name;
        set
        {
            name = value;
            if (notifies) PropertyChanged?.Invoke(this, new(nameof(Name)));
        }
    }

    public override string ToString() => name;
}

/// <summary>
/// An item that is equal to every other one with its number, whatever its name is.
/// </summary>
internal sealed class Desk(int number, string name)
{
    public string Name { get; } = name;

    private int Number { get; } = number;

    public override bool Equals(object? obj) => obj is Desk other && other.Number == Number;

    public override int GetHashCode() => Number;

    public override string ToString() => Name;
}

/// <summary>
/// An item that renames a room while the box reads the texts of the items.
/// </summary>
internal sealed class Renamer(Room room, string name)
{
    public override string ToString()
    {
        room.Name = name;
        return nameof(Renamer);
    }
}

/// <summary>
/// An item whose name is that of the first room of its collection.
/// </summary>
internal sealed class Wing(Room room)
{
    public ObservableCollection<Room> Rooms { get; } = [room];
}

/// <summary>
/// An item whose name is a step away from it.
/// </summary>
internal sealed partial class Booking(Room room)
{
    public Room Room { get; } = room;
}
