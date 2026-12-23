namespace Ecierge.Uno.App.UITests;

using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Microsoft.Playwright;

using static Microsoft.Playwright.Assertions;

/// <summary>
/// <c>GroupedComboBox</c> with the real keyboard of a browser. The runtime tests of the sample app cover the rest, the pointer included.
/// </summary>
/// <remarks>
/// <para>
/// The drop-down of the page shows ten persons in three columns, first those of 30 and over: Alice, Charlie and Frank are the first row, Heidi, Bob and David the second one.
/// </para>
/// <para>
/// A browser cannot read the dependency properties of the box, so the tests look at what a user sees: the items of the open drop-down, the item that has the focus and the text that the box shows for its selection.
/// </para>
/// </remarks>
[TestClass]
public class Given_GroupedComboBox : TestBase
{
    private ILocator Box => ByAutomationId("GroupedComboBox");

    private ILocator CheckBox => ByAutomationId("IsGroupedComboBoxEditableCheckBox");

    /// <summary>
    /// The items exist in the page only while the drop-down is open.
    /// </summary>
    private ILocator Items => Page.Locator("[xamltype$='GroupedComboBoxItem']");

    /// <summary>
    /// The element that has the focus, which is an item of the open drop-down or a part of the box.
    /// </summary>
    private ILocator Focused => Page.Locator(":focus");

    /// <summary>
    /// Waits for the app to show the page, so that no test starts on the splash screen.
    /// </summary>
    [TestInitialize]
    public async Task LoadPage() =>
        await Expect(Box).ToBeVisibleAsync(new LocatorAssertionsToBeVisibleOptions { Timeout = (float)Constants.AppLoadTimeout.TotalMilliseconds });

    [TestMethod]
    public async Task Tab_must_reach_the_box_and_F4_must_open_the_drop_down_and_focus_the_first_item()
    {
        await SetEditableAsync(false);

        await Page.Keyboard.PressAsync("Tab");
        await ExpectBoxHasFocusAsync();

        await Page.Keyboard.PressAsync("F4");
        await ExpectDropDownAsync(isOpen: true);
        await ExpectFocusAsync("Alice");
        await ExpectNoSelectionAsync();
    }

    [TestMethod]
    public async Task Arrow_keys_must_move_in_all_directions_and_Enter_must_select_the_item()
    {
        await SetEditableAsync(false);
        await OpenWithKeyboardAsync();

        await PressAsync("ArrowDown", "Heidi");
        await PressAsync("ArrowRight", "Bob");
        await PressAsync("ArrowUp", "Charlie");
        await PressAsync("ArrowLeft", "Alice");
        await PressAsync("ArrowUp", "Alice");
        await PressAsync("ArrowRight", "Charlie");
        await ExpectNoSelectionAsync("Moving the focus changed the selection.");

        await Page.Keyboard.PressAsync("Enter");
        await ExpectDropDownAsync(isOpen: false);
        await ExpectSelectionAsync("Charlie");
        await ExpectBoxHasFocusAsync("The box did not get the focus back with the item.");
    }

    [TestMethod]
    public async Task Escape_must_close_the_drop_down_and_keep_the_selection()
    {
        await SetEditableAsync(false);
        await OpenWithKeyboardAsync();
        await Page.Keyboard.PressAsync("Enter");
        await ExpectDropDownAsync(isOpen: false);

        await Page.Keyboard.PressAsync("F4");
        await ExpectFocusAsync("Alice");
        await PressAsync("ArrowDown", "Heidi");
        await Page.Keyboard.PressAsync("Escape");

        await ExpectDropDownAsync(isOpen: false);
        await ExpectSelectionAsync("Alice");
        await ExpectBoxHasFocusAsync("The box did not get the focus back.");
    }

    [TestMethod]
    public async Task Typing_the_text_of_an_item_in_an_editable_box_must_select_it()
    {
        await SetEditableAsync(true);
        await Page.Keyboard.PressAsync("Tab");

        await Page.Keyboard.TypeAsync("grace");

        // An editable box keeps the text that was typed, so the field cannot tell the selection. The drop-down can: it opens on the selected item, and on the first one when there is no selection.
        await Page.Keyboard.PressAsync("F4");
        await ExpectDropDownAsync(isOpen: true);
        await ExpectFocusAsync("Grace");
    }

    /// <summary>
    /// Sets the check box in front of the box and leaves the focus on it. The page starts with the box not editable, and the check box shows no state in the DOM, so the clicks that lead to the wanted state are counted.
    /// </summary>
    /// <remarks>
    /// The app handles a click after Playwright is done with it, and a key pressed before the box built its editable text box gets lost, so this waits for that text box.
    /// </remarks>
    private async Task SetEditableAsync(bool isEditable)
    {
        await CheckBox.ClickAsync();
        if (isEditable)
        {
            await Expect(Box.Locator("[xamlautomationid='EditableText'] textarea"), "The box did not become editable.").ToBeVisibleAsync();
        }
        else
        {
            await CheckBox.ClickAsync();
        }
    }

    private async Task OpenWithKeyboardAsync()
    {
        await Page.Keyboard.PressAsync("Tab");
        await Page.Keyboard.PressAsync("F4");
        await ExpectFocusAsync("Alice");
    }

    private async Task PressAsync(string key, string focusedItem)
    {
        await Page.Keyboard.PressAsync(key);
        await ExpectFocusAsync(focusedItem);
    }

    private async Task ExpectFocusAsync(string text) =>
        await Expect(Focused, $"The focus did not get to '{text}'.").ToHaveTextAsync(new Regex($@"^\s*{Regex.Escape(text)}"));

    private async Task ExpectBoxHasFocusAsync(string message = "The box does not have the focus.") =>
        await Expect(Page.Locator("[xamlautomationid='GroupedComboBox']:focus-within"), message).ToHaveCountAsync(1);

    private async Task ExpectDropDownAsync(bool isOpen)
    {
        if (isOpen)
        {
            await Expect(Items.First, "The drop-down did not open.").ToBeVisibleAsync();
        }
        else
        {
            await Expect(Items, "The drop-down did not close.").ToHaveCountAsync(0);
        }
    }

    /// <summary>
    /// A box without a selection shows its placeholder, and the placeholder is gone as soon as an item is selected.
    /// </summary>
    private async Task ExpectNoSelectionAsync(string message = "The box has a selection.") =>
        await Expect(Box.Locator("[xamlautomationid='PlaceholderTextBlock']"), message).ToBeVisibleAsync();

    /// <summary>
    /// A box that is not editable shows its selection with the template of the items, in the field that shares the place of the placeholder.
    /// </summary>
    /// <remarks>
    /// The collapsed text box keeps the text of the selection too, so it cannot tell what a user sees.
    /// </remarks>
    private async Task ExpectSelectionAsync(string text)
    {
        var field = Box.Locator("[xamlautomationid='MainGrid'] > [xamlautomationid='ContentPresenter']");
        await Expect(field, "The field of the selection is not shown.").ToBeVisibleAsync();
        await Expect(field, $"'{text}' is not selected.").ToHaveTextAsync(new Regex($@"^\s*{Regex.Escape(text)}"));
    }
}
