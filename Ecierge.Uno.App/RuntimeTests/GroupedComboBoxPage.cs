namespace Ecierge.Uno.App.RuntimeTests;

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;

using Ecierge.Uno.Controls;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Windows.Foundation;
using Windows.System;

using global::Uno.UI.RuntimeTests;

/// <summary>
/// A loaded page with a <see cref="GroupedComboBox"/> between two buttons, for the tests of the box: the buttons are the neighbors that the focus comes from and goes to.
/// </summary>
internal sealed class GroupedComboBoxPage
{
    private GroupedComboBoxPage(Panel panel, Button before, GroupedComboBox box, Button after, ObservableCollection<FloorGroup> groups)
    {
        Panel = panel;
        Before = before;
        Box = box;
        After = after;
        Groups = groups;
    }

    public Panel Panel { get; }

    public Button Before { get; }

    public GroupedComboBox Box { get; }

    public Button After { get; }

    public ObservableCollection<FloorGroup> Groups { get; }

    public XamlRoot Root => Panel.XamlRoot!;

    /// <summary>
    /// All items in the order of the groups.
    /// </summary>
    public List<Floor> Floors => [.. Groups.SelectMany(group => group)];

    public TextBox TextBox => UIHelper.GetChild<TextBox>("EditableText", Box);

    /// <summary>
    /// The presenter of the selection of a box that is not editable. The templates of the button and of the text box have parts with the same name, so the parent tells it apart.
    /// </summary>
    public ContentPresenter Field => UIHelper.GetChild<ContentPresenter>(part => part.Name == "ContentPresenter" && VisualTreeHelper.GetParent(part) is Grid { Name: "MainGrid" }, Box);

    public TextBlock Placeholder => UIHelper.GetChild<TextBlock>("PlaceholderTextBlock", Box);

    public Popup Popup => UIHelper.GetChild<Popup>("Popup", Box);

    public Button DropDownButton => UIHelper.GetChild<Button>("DropDownButton", Box);

    /// <summary>
    /// The content of the drop-down panel, which is not a descendant of the box in the visual tree.
    /// </summary>
    public FrameworkElement DropDown => (FrameworkElement)Popup.Child;

    public object? Focused => FocusManager.GetFocusedElement(Root);

    /// <summary>
    /// The item whose container has the focus.
    /// </summary>
    public object? FocusedItem => Focused is SelectorItem container ? Box.ItemFromContainer(container) : null;

    /// <summary>
    /// The part of the box that takes the focus while the drop-down is closed.
    /// </summary>
    public Control FocusTarget => Box.IsEditable ? TextBox : Box;

    /// <summary>
    /// Loads the page. The groups are uneven, so that the columns of the drop-down are uneven too.
    /// </summary>
    /// <param name="isEditable">Whether the box is editable.</param>
    /// <param name="configure">Changes the box before it loads.</param>
    /// <param name="groups">The groups to show instead of the default ones.</param>
    public static async Task<GroupedComboBoxPage> LoadAsync(bool isEditable = false, Action<GroupedComboBox>? configure = null, FloorGroup[]? groups = null)
    {
        ObservableCollection<FloorGroup> source =
            [.. groups ?? [new FloorGroup("North", "N1", "N2", "N3", "N4", "N5"), new FloorGroup("East", "E1"), new FloorGroup("South", "S1", "S2", "S3", "S4")]];
        var box = new GroupedComboBox
        {
            Width = 340,
            IsEditable = isEditable,
            PlaceholderText = "Select a floor",
            ItemsSource = new CollectionViewSource { IsSourceGrouped = true, Source = source }.View,
        };
        box.GroupStyle.Add(new GroupStyle { HeaderTemplate = TextTemplate(nameof(FloorGroup.Key)) });
        configure?.Invoke(box);

        var before = new Button { Content = "Before" };
        var after = new Button { Content = "After" };
        var panel = new StackPanel { Spacing = 8, Padding = new Thickness(40), HorizontalAlignment = HorizontalAlignment.Left, Children = { before, box, after } };
        await UIHelper.Load(panel);
        await UIHelper.WaitForIdle();

        return new GroupedComboBoxPage(panel, before, box, after, source);
    }

    /// <summary>
    /// Opens the drop-down with a key press, after the box got the focus.
    /// </summary>
    public async Task OpenWithKeyboardAsync()
    {
        await FocusBoxAsync();
        await PressAsync(VirtualKey.F4);
        Assert.IsTrue(Box.IsDropDownOpen, "F4 did not open the drop-down.");
    }

    public async Task FocusBoxAsync()
    {
        FocusTarget.Focus(FocusState.Keyboard);
        await UIHelper.WaitForIdle();
    }

    public async Task SetDropDownOpenAsync(bool isOpen)
    {
        Box.IsDropDownOpen = isOpen;
        await UIHelper.WaitForIdle();
    }

    /// <summary>
    /// Gives the focus to the container of an item of the open drop-down.
    /// </summary>
    public async Task FocusItemAsync(object item)
    {
        ContainerOf(item).Focus(FocusState.Keyboard);
        await UIHelper.WaitForIdle();
        Assert.AreEqual(item, FocusedItem, "The container of the item did not take the focus.");
    }

    public async Task ToggleWithButtonAsync()
    {
        var peer = FrameworkElementAutomationPeer.CreatePeerForElement(DropDownButton);
        ((IInvokeProvider)peer!.GetPattern(PatternInterface.Invoke)!).Invoke();
        await UIHelper.WaitForIdle();
    }

    public Task PressAsync(VirtualKey key, VirtualKeyModifiers modifiers = VirtualKeyModifiers.None) => TestInput.PressAsync(Root, key, modifiers);

    public Task TypeAsync(string text) => TestInput.TypeAsync(Root, text);

    public SelectorItem ContainerOf(object item)
    {
        var container = Box.ContainerFromItem(item) as SelectorItem;
        Assert.IsNotNull(container, $"The drop-down has no container for '{item}'.");
        return container;
    }

    /// <summary>
    /// The place of the container of an item in the drop-down panel.
    /// </summary>
    public Rect BoundsOf(object item)
    {
        var container = ContainerOf(item);
        return container.TransformToVisual(DropDown).TransformBounds(new Rect(0, 0, container.ActualWidth, container.ActualHeight));
    }

    /// <summary>
    /// The items of the open drop-down by columns, from left to right, and from top to bottom in each column, whatever group they belong to.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<Floor>> Columns() =>
        Floors.GroupBy(floor => Math.Round(BoundsOf(floor).Left)).OrderBy(column => column.Key).Select(column => column.OrderBy(floor => BoundsOf(floor).Top).ToList()).ToList();

    /// <summary>
    /// The text that the box shows for its selection.
    /// </summary>
    public string DisplayedText()
    {
        // The presenter builds its content with the next layout
        Box.UpdateLayout();
        return Box.IsEditable
            ? TextBox.Text
            : TextOf(Field);
    }

    /// <summary>
    /// The text of all text blocks in the element, for example in the container of an item.
    /// </summary>
    public static string TextOf(DependencyObject element) => string.Concat(UIHelper.GetChildren<TextBlock>(element).Select(block => block.Text));

    /// <summary>
    /// Whether the placeholder is shown: an element counts as shown only when no element above it is collapsed.
    /// </summary>
    public bool IsPlaceholderShown()
    {
        for (DependencyObject? element = Placeholder; element is not null && !ReferenceEquals(element, Box); element = VisualTreeHelper.GetParent(element))
        {
            if (element is UIElement { Visibility: Visibility.Collapsed }) return false;
        }

        return true;
    }

    /// <summary>
    /// Disables the containers of the floors with the names as soon as they are made, which is when the drop-down opens for the first time.
    /// </summary>
    public static void DisableFromTheStart(GroupedComboBox box, params string[] names)
    {
        // The style of the box gives every container one style, which wins over the selector
        box.ItemContainerStyle = null;
        box.ItemContainerStyleSelector = new DisabledFloors(names);
    }

    /// <summary>
    /// Disables the containers of the items with the names. The drop-down opens once to create them, and a container that the box prepares again for such an item is disabled again.
    /// </summary>
    /// <remarks>
    /// WinUI raises <see cref="ListViewBase.ContainerContentChanging"/> only for a virtualizing panel, so the containers that already exist are disabled directly.
    /// </remarks>
    public async Task DisableItemsAsync(params string[] names)
    {
        bool IsItemEnabled(object item) => item is not Floor floor || !names.Contains(floor.Name);

        Box.ContainerContentChanging += (_, e) => e.ItemContainer.IsEnabled = IsItemEnabled(e.Item);
        await SetDropDownOpenAsync(true);
        foreach (var floor in Floors) ContainerOf(floor).IsEnabled = IsItemEnabled(floor);
        await SetDropDownOpenAsync(false);
    }

    /// <summary>
    /// A template that shows a property of its data.
    /// </summary>
    public static DataTemplate TextTemplate(string path) =>
        (DataTemplate)XamlReader.Load($$"""<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBlock Text="{Binding {{path}}}" /></DataTemplate>""");
}

/// <summary>
/// The style of the containers of the floors with the names, which disables them.
/// </summary>
internal sealed partial class DisabledFloors(params string[] names) : StyleSelector
{
    protected override Style? SelectStyleCore(object item, DependencyObject container)
    {
        if (item is not Floor floor || !names.Contains(floor.Name)) return null;

        var style = new Style(typeof(GroupedComboBoxItem));
        style.Setters.Add(new Setter(Control.IsEnabledProperty, false));
        return style;
    }
}

/// <summary>
/// A group of the items of the drop-down.
/// </summary>
internal sealed class FloorGroup : ObservableCollection<Floor>
{
    public FloorGroup(string key, params string[] names)
        : base(names.Select(name => new Floor(key, name)))
    {
        Key = key;
    }

    public string Key { get; }
}

/// <summary>
/// An item of the drop-down.
/// </summary>
internal sealed record Floor(string Building, string Name)
{
    public override string ToString() => Name;
}
