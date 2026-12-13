namespace Ecierge.Uno.App.UITests;

using System;
using System.Linq;

using OpenQA.Selenium;

/// <summary>
/// <c>GroupedComboBox</c> with the real keyboard of a browser. The runtime tests of the sample app cover the rest, the pointer included.
/// </summary>
/// <remarks>
/// The drop-down of the page shows ten persons in three columns, first those of 30 and over: Alice, Charlie and Frank are the first row, Heidi, Bob and David the second one.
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
        SetEditable(false);

        App.EnterText(Keys.Tab);
        Assert.StartsWith("GroupedComboBox", FocusedText());

        App.EnterText(Keys.F4);
        WaitForDropDown(isOpen: true);
        WaitForFocus("Alice");
        Assert.AreEqual("-1", ValueOf("SelectedIndex"));
    }

    [TestMethod]
    public void Arrow_keys_must_move_in_all_directions_and_Enter_must_select_the_item()
    {
        SetEditable(false);
        OpenWithKeyboard();

        Press(Keys.Down, "Heidi");
        Press(Keys.Right, "Bob");
        Press(Keys.Up, "Charlie");
        Press(Keys.Left, "Alice");
        Press(Keys.Up, "Alice");
        Press(Keys.Right, "Charlie");
        Assert.AreEqual("-1", ValueOf("SelectedIndex"), "Moving the focus changed the selection.");

        App.PressEnter();
        WaitForDropDown(isOpen: false);
        Assert.AreEqual("1", ValueOf("SelectedIndex"));
        Assert.Contains("Charlie", FocusedText(), "The box did not get the focus back with the item.");
    }

    [TestMethod]
    public void Escape_must_close_the_drop_down_and_keep_the_selection()
    {
        SetEditable(false);
        OpenWithKeyboard();
        App.PressEnter();
        WaitForDropDown(isOpen: false);

        App.EnterText(Keys.F4);
        WaitForFocus("Alice");
        Press(Keys.Down, "Heidi");
        App.EnterText(Keys.Escape);

        WaitForDropDown(isOpen: false);
        Assert.AreEqual("0", ValueOf("SelectedIndex"));
        Assert.Contains("Alice", FocusedText(), "The box did not get the focus back.");
    }

    [TestMethod]
    public void Typing_the_text_of_an_item_in_an_editable_box_must_select_it()
    {
        SetEditable(true);
        App.EnterText(Keys.Tab);

        App.EnterText("grace");

        App.WaitFor(() => ValueOf("SelectedIndex") == "7", "The typed text did not select the item.");
    }

    /// <summary>
    /// Sets the check box in front of the box and leaves the focus on it.
    /// </summary>
    private void SetEditable(bool isEditable)
    {
        do
        {
            App.Tap(IsEditableCheckBox);
        }
        while (ValueOf("IsEditable") != isEditable.ToString());
    }

    private void OpenWithKeyboard()
    {
        App.EnterText(Keys.Tab);
        App.EnterText(Keys.F4);
        WaitForFocus("Alice");
    }

    private void Press(string key, string focusedItem)
    {
        App.EnterText(key);
        WaitForFocus(focusedItem);
    }

    private void WaitForFocus(string text) =>
        App.WaitFor(() => FocusedText().StartsWith(text, StringComparison.Ordinal), $"The focus did not get to '{text}'.");

    private void WaitForDropDown(bool isOpen) =>
        App.WaitFor(() => ValueOf("IsDropDownOpen") == isOpen.ToString(), $"IsDropDownOpen did not become {isOpen}.");

    private string FocusedText() => App.Invoke("eval", "document.activeElement.innerText")?.ToString()?.Trim() ?? string.Empty;

    private string? ValueOf(string property) =>
        App.Query(q => Box(q).GetDependencyPropertyValue(property).Value<object>()).Single()?.ToString();
}
