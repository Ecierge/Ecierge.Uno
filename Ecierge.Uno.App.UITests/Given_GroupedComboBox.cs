namespace Ecierge.Uno.App.UITests;

using System;
using System.Linq;

using OpenQA.Selenium;

/// <summary>
/// <c>GroupedComboBox</c> with the real keyboard of a browser. The runtime tests of the sample app cover the rest, the pointer included.
/// </summary>
/// <remarks>
/// The drop-down of the page shows five groups of five items in three columns: items 0 to 2 of the first group are the first row, items 3 and 4 start the second one.
/// </remarks>
[TestClass]
public class Given_GroupedComboBox : TestBase
{
    private static readonly Query Box = q => q.All().Marked("GroupedComboBox");
    private static readonly Query IsEditableCheckBox = q => q.All().Marked("IsGroupedComboBoxEditableCheckBox");

    /// <summary>
    /// Loads the page again, so that no test depends on the selection or the page that another one left.
    /// </summary>
    [TestInitialize]
    public void LoadPage()
    {
        App.Invoke("location.reload", string.Empty);
        App.WaitForElement(Box, timeout: TimeSpan.FromMinutes(1));
    }

    [TestMethod]
    public void Tab_must_reach_the_box_and_F4_must_open_the_drop_down_and_focus_the_first_item()
    {
        MakeNotEditable();

        App.EnterText(Keys.Tab);
        Assert.StartsWith("GroupedComboBox", FocusedText());

        App.EnterText(Keys.F4);
        WaitForDropDown(isOpen: true);
        WaitForFocus("(Group 0, Item 0)");
        Assert.AreEqual("-1", ValueOf("SelectedIndex"));
    }

    [TestMethod]
    public void Arrow_keys_must_move_in_all_directions_and_Enter_must_select_the_item()
    {
        MakeNotEditable();
        OpenWithKeyboard();

        Press(Keys.Down, "(Group 0, Item 3)");
        Press(Keys.Right, "(Group 0, Item 4)");
        Press(Keys.Up, "(Group 0, Item 1)");
        Press(Keys.Left, "(Group 0, Item 0)");
        Press(Keys.Up, "(Group 0, Item 0)");
        Press(Keys.Right, "(Group 0, Item 1)");
        Assert.AreEqual("-1", ValueOf("SelectedIndex"), "Moving the focus changed the selection.");

        App.PressEnter();
        WaitForDropDown(isOpen: false);
        Assert.AreEqual("1", ValueOf("SelectedIndex"));
        Assert.Contains("(Group 0, Item 1)", FocusedText(), "The box did not get the focus back with the item.");
    }

    [TestMethod]
    public void Escape_must_close_the_drop_down_and_keep_the_selection()
    {
        MakeNotEditable();
        OpenWithKeyboard();
        App.PressEnter();
        WaitForDropDown(isOpen: false);

        App.EnterText(Keys.F4);
        WaitForFocus("(Group 0, Item 0)");
        Press(Keys.Down, "(Group 0, Item 3)");
        App.EnterText(Keys.Escape);

        WaitForDropDown(isOpen: false);
        Assert.AreEqual("0", ValueOf("SelectedIndex"));
        Assert.Contains("(Group 0, Item 0)", FocusedText(), "The box did not get the focus back.");
    }

    [TestMethod]
    public void Typing_the_text_of_an_item_in_an_editable_box_must_select_it()
    {
        App.Tap(IsEditableCheckBox);
        App.Tap(IsEditableCheckBox);
        App.EnterText(Keys.Tab);

        App.EnterText("(group 2, item 3)");

        App.WaitFor(() => ValueOf("SelectedIndex") == "13", "The typed text did not select the item.");
    }

    /// <summary>
    /// Clears the check box in front of the box, which leaves the focus on the check box.
    /// </summary>
    private void MakeNotEditable()
    {
        App.Tap(IsEditableCheckBox);
        App.WaitFor(() => ValueOf("IsEditable") == "False", "The box is still editable.");
    }

    private void OpenWithKeyboard()
    {
        App.EnterText(Keys.Tab);
        App.EnterText(Keys.F4);
        WaitForFocus("(Group 0, Item 0)");
    }

    private void Press(string key, string focusedItem)
    {
        App.EnterText(key);
        WaitForFocus(focusedItem);
    }

    private void WaitForFocus(string text) =>
        App.WaitFor(() => FocusedText() == text, $"The focus did not get to '{text}'.");

    private void WaitForDropDown(bool isOpen) =>
        App.WaitFor(() => ValueOf("IsDropDownOpen") == isOpen.ToString(), $"IsDropDownOpen did not become {isOpen}.");

    private string FocusedText() => App.Invoke("eval", "document.activeElement.innerText")?.ToString()?.Trim() ?? string.Empty;

    private string? ValueOf(string property) =>
        App.Query(q => Box(q).GetDependencyPropertyValue(property).Value<object>()).Single()?.ToString();
}
