namespace Ecierge.Uno.App.RuntimeTests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;

using CommunityToolkit.WinUI;

using Ecierge.Uno.Controls;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using global::Uno.UI.RuntimeTests;

/// <summary>
/// <see cref="SensitivePasswordBox"/> in a live tree: the reveal button that runs <see cref="SensitivePasswordBox.UnlockCommand"/> while the data is locked and shows or hides the value while it is unlocked, <see cref="SensitivePasswordBox.IsRevealAll"/>, <see cref="SensitivePasswordBox.CanView"/>, <see cref="SensitivePasswordBox.IsReadOnly"/> and the value that goes both ways between the field and its inner password box.
/// </summary>
/// <remarks>
/// Every test loads the fields of a page that all show its sensitive data: the page sets the access of every field, the way a view model binds it to all of them. The reveal button is clicked through its automation peer.
/// </remarks>
[TestClass]
[RunsOnUIThread]
public sealed class SensitivePasswordBoxTests
{
    // The glyphs of the reveal button: an eye shows the value, a crossed-out eye hides it.
    private const string ShowGlyph = "";
    private const string HideGlyph = "";

    private const string Secret = "Correct horse battery staple";

    [TestMethod]
    public async Task Locked_field_must_hide_its_value_behind_an_enabled_show_button()
    {
        var page = await LoadPageAsync();

        var field = page.Fields[0];
        var button = RevealButtonOf(field);
        Assert.AreEqual(PasswordRevealMode.Hidden, RevealModeOf(field));
        Assert.AreEqual(Visibility.Visible, button.Visibility);
        Assert.IsTrue(button.IsEnabled);
        Assert.AreEqual(ShowGlyph, button.Content);
        Assert.AreEqual("Show", AutomationProperties.GetName(button));
        Assert.AreEqual("Show", ToolTipService.GetToolTip(button));
    }

    [TestMethod]
    public async Task Reveal_button_of_a_locked_field_must_run_the_unlock_command_and_keep_the_value_hidden()
    {
        var page = await LoadPageAsync();
        var field = page.Fields[0];

        await ClickAsync(RevealButtonOf(field));

        Assert.AreEqual(1, page.UnlockRuns);
        Assert.AreEqual(SensitiveDataAccess.Unlocking, field.Access);
        Assert.AreEqual(PasswordRevealMode.Hidden, RevealModeOf(field));
    }

    [TestMethod]
    public async Task Field_must_show_its_value_once_the_unlock_its_button_asked_for_succeeds()
    {
        var page = await LoadPageAsync();
        var field = page.Fields[0];
        await ClickAsync(RevealButtonOf(field));

        await page.SetAccessAsync(SensitiveDataAccess.Unlocked);

        var button = RevealButtonOf(field);
        Assert.AreEqual(PasswordRevealMode.Visible, RevealModeOf(field));
        Assert.AreEqual(HideGlyph, button.Content);
        Assert.AreEqual("Hide", AutomationProperties.GetName(button));
        Assert.AreEqual("Hide", ToolTipService.GetToolTip(button));
    }

    [TestMethod]
    public async Task Failed_unlock_must_keep_the_value_hidden_after_the_next_unlock()
    {
        var page = await LoadPageAsync();
        var field = page.Fields[0];
        await ClickAsync(RevealButtonOf(field));

        await page.SetAccessAsync(SensitiveDataAccess.Locked);
        await page.SetAccessAsync(SensitiveDataAccess.Unlocked);

        Assert.AreEqual(PasswordRevealMode.Hidden, RevealModeOf(field), "The field forgets the request of its button when the unlock fails.");
    }

    [TestMethod]
    public async Task Unlock_asked_for_by_another_field_must_keep_the_value_hidden()
    {
        var page = await LoadPageAsync(fieldCount: 2);
        var asking = page.Fields[0];
        var other = page.Fields[1];
        await ClickAsync(RevealButtonOf(asking));

        await page.SetAccessAsync(SensitiveDataAccess.Unlocked);

        Assert.AreEqual(PasswordRevealMode.Visible, RevealModeOf(asking));
        Assert.AreEqual(PasswordRevealMode.Hidden, RevealModeOf(other));
    }

    [TestMethod]
    public async Task Reveal_button_of_an_unlocked_field_must_show_and_hide_the_value_without_unlocking()
    {
        var page = await LoadPageAsync();
        var field = page.Fields[0];
        await page.SetAccessAsync(SensitiveDataAccess.Unlocked);

        await ClickAsync(RevealButtonOf(field));

        Assert.AreEqual(PasswordRevealMode.Visible, RevealModeOf(field));

        await ClickAsync(RevealButtonOf(field));

        Assert.AreEqual(PasswordRevealMode.Hidden, RevealModeOf(field));
        Assert.AreEqual(ShowGlyph, RevealButtonOf(field).Content);
        Assert.AreEqual(0, page.UnlockRuns);
    }

    [TestMethod]
    public async Task Reveal_all_must_show_the_values_of_all_fields_only_while_the_data_is_unlocked()
    {
        var page = await LoadPageAsync(fieldCount: 2);

        await page.SetRevealAllAsync(true);

        Assert.AreSequenceEqual([PasswordRevealMode.Hidden, PasswordRevealMode.Hidden], page.Fields.Select(RevealModeOf), "The data is locked.");

        await page.SetAccessAsync(SensitiveDataAccess.Unlocked);

        Assert.AreSequenceEqual([PasswordRevealMode.Visible, PasswordRevealMode.Visible], page.Fields.Select(RevealModeOf));

        await page.SetRevealAllAsync(false);

        Assert.AreSequenceEqual([PasswordRevealMode.Hidden, PasswordRevealMode.Hidden], page.Fields.Select(RevealModeOf));
    }

    [TestMethod]
    public async Task Reveal_all_turned_off_during_an_unlock_must_keep_the_value_hidden()
    {
        var page = await LoadPageAsync();
        var field = page.Fields[0];
        await ClickAsync(RevealButtonOf(field));

        await page.SetRevealAllAsync(true);
        await page.SetRevealAllAsync(false);
        await page.SetAccessAsync(SensitiveDataAccess.Unlocked);

        Assert.AreEqual(PasswordRevealMode.Hidden, RevealModeOf(field), "The field shows its value although \"Show all\" was turned off after its button asked for the unlock.");
    }

    [TestMethod]
    public async Task Locking_the_data_must_hide_the_value_until_the_button_shows_it_again()
    {
        var page = await LoadPageAsync();
        var field = page.Fields[0];
        await page.SetAccessAsync(SensitiveDataAccess.Unlocked);
        await ClickAsync(RevealButtonOf(field));

        await page.SetAccessAsync(SensitiveDataAccess.Locked);

        Assert.AreEqual(PasswordRevealMode.Hidden, RevealModeOf(field));

        await page.SetAccessAsync(SensitiveDataAccess.Unlocked);

        Assert.AreEqual(PasswordRevealMode.Hidden, RevealModeOf(field), "The field forgets that its button showed the value when the data is locked.");
    }

    [TestMethod]
    public async Task Field_the_user_may_not_view_must_hide_its_value_and_its_button()
    {
        var page = await LoadPageAsync();
        var field = page.Fields[0];
        await page.SetAccessAsync(SensitiveDataAccess.Unlocked);
        await ClickAsync(RevealButtonOf(field));

        field.CanView = false;
        await UIHelper.WaitForIdle();

        Assert.AreEqual(PasswordRevealMode.Hidden, RevealModeOf(field));
        Assert.AreEqual(Visibility.Collapsed, RevealButtonOf(field).Visibility);
    }

    [TestMethod]
    public async Task Field_the_user_may_view_again_must_show_its_button_but_not_its_value()
    {
        var page = await LoadPageAsync();
        var field = page.Fields[0];
        await page.SetAccessAsync(SensitiveDataAccess.Unlocked);
        await ClickAsync(RevealButtonOf(field));
        field.CanView = false;
        await UIHelper.WaitForIdle();

        field.CanView = true;
        await UIHelper.WaitForIdle();

        Assert.AreEqual(Visibility.Visible, RevealButtonOf(field).Visibility);
        Assert.AreEqual(PasswordRevealMode.Hidden, RevealModeOf(field), "The field forgets that its button showed the value when the user may not view it.");
    }

    [TestMethod]
    public async Task Reveal_button_must_be_disabled_while_the_data_unlocks()
    {
        var page = await LoadPageAsync();
        var button = RevealButtonOf(page.Fields[0]);

        await page.SetAccessAsync(SensitiveDataAccess.Unlocking);

        Assert.IsFalse(button.IsEnabled);

        await page.SetAccessAsync(SensitiveDataAccess.Unlocked);

        Assert.IsTrue(button.IsEnabled);
    }

    [TestMethod]
    public async Task Reveal_button_must_not_run_an_unlock_command_that_cannot_execute()
    {
        var page = await LoadPageAsync();
        page.CanUnlock = false;
        var field = page.Fields[0];

        await ClickAsync(RevealButtonOf(field));
        await page.SetAccessAsync(SensitiveDataAccess.Unlocked);

        Assert.AreEqual(0, page.UnlockRuns);
        Assert.AreEqual(PasswordRevealMode.Hidden, RevealModeOf(field), "A click that did not unlock the data does not show the value after the next unlock.");
    }

    [TestMethod]
    public async Task Reveal_button_must_be_reachable_with_the_keyboard_and_show_the_focus()
    {
        var page = await LoadPageAsync();
        var field = page.Fields[0];

        var button = RevealButtonOf(field);

        Assert.AreSame(button, FocusManager.FindFirstFocusableElement(PasswordBoxOf(field)), "Tab does not reach the reveal button.");
        Assert.IsTrue(button.UseSystemFocusVisuals, "The focused reveal button shows no focus rectangle.");
    }

    [TestMethod]
    public async Task Focused_reveal_button_that_starts_an_unlock_must_leave_the_focus_in_its_field()
    {
        var page = await LoadPageAsync(fieldCount: 2);
        var field = page.Fields[0];
        var button = RevealButtonOf(field);
        Assert.IsTrue(button.Focus(FocusState.Keyboard), "The reveal button does not take the keyboard focus.");
        await UIHelper.WaitForIdle();

        await ClickAsync(button);

        Assert.AreSame(PasswordBoxOf(field), FocusManager.GetFocusedElement(field.XamlRoot!), "The focus left the field.");
    }

    [TestMethod]
    public async Task Password_set_before_and_after_loading_must_reach_the_password_box()
    {
        var page = await LoadPageAsync();
        var field = page.Fields[0];

        Assert.AreEqual(Secret, PasswordBoxOf(field).Password, "The value set before the template was applied.");

        field.Password = "Changed";
        await UIHelper.WaitForIdle();

        Assert.AreEqual("Changed", PasswordBoxOf(field).Password);
    }

    [TestMethod]
    public async Task Value_entered_in_the_password_box_must_reach_the_Password_property()
    {
        var page = await LoadPageAsync();
        var field = page.Fields[0];

        PasswordBoxOf(field).Password = "Entered";
        await UIHelper.WaitForIdle();

        Assert.AreEqual("Entered", field.Password);
    }

    [TestMethod]
    public async Task Value_entered_in_a_read_only_field_must_be_undone()
    {
        var page = await LoadPageAsync();
        var field = page.Fields[0];
        field.IsReadOnly = true;
        var passwords = RecordPasswords(field);

        PasswordBoxOf(field).Password = "Entered";
        await UIHelper.WaitForIdle();

        Assert.AreEqual(Secret, PasswordBoxOf(field).Password, "The password box keeps what the user entered.");
        Assert.AreEqual(Secret, field.Password);
        Assert.IsEmpty(passwords, "A binding saw the entered value before it was undone.");
    }

    [TestMethod]
    public async Task Value_cleared_in_a_read_only_field_must_be_undone()
    {
        var page = await LoadPageAsync();
        var field = page.Fields[0];
        field.IsReadOnly = true;

        PasswordBoxOf(field).Password = string.Empty;
        await UIHelper.WaitForIdle();

        Assert.AreEqual(Secret, PasswordBoxOf(field).Password, "The password box stays empty.");
        Assert.AreEqual(Secret, field.Password);
    }

    [TestMethod]
    public async Task Password_set_on_a_read_only_field_must_reach_the_password_box()
    {
        var page = await LoadPageAsync();
        var field = page.Fields[0];
        field.IsReadOnly = true;

        field.Password = "Changed";
        await UIHelper.WaitForIdle();

        Assert.AreEqual("Changed", PasswordBoxOf(field).Password);
        Assert.AreEqual("Changed", field.Password);
    }

    [TestMethod]
    public async Task Field_that_is_no_longer_read_only_must_take_the_entered_value()
    {
        var page = await LoadPageAsync();
        var field = page.Fields[0];
        field.IsReadOnly = true;
        await UIHelper.WaitForIdle();

        field.IsReadOnly = false;
        PasswordBoxOf(field).Password = "Entered";
        await UIHelper.WaitForIdle();

        Assert.AreEqual("Entered", field.Password);
    }

    [TestMethod]
    public async Task Reveal_button_of_a_read_only_field_must_unlock_show_and_hide_the_value()
    {
        var page = await LoadPageAsync();
        var field = page.Fields[0];
        field.IsReadOnly = true;

        await ClickAsync(RevealButtonOf(field));
        await page.SetAccessAsync(SensitiveDataAccess.Unlocked);

        Assert.AreEqual(1, page.UnlockRuns);
        Assert.AreEqual(PasswordRevealMode.Visible, RevealModeOf(field));

        await ClickAsync(RevealButtonOf(field));

        Assert.AreEqual(PasswordRevealMode.Hidden, RevealModeOf(field));
    }

    [TestMethod]
    public async Task Replacing_the_template_of_the_password_box_must_hook_up_the_new_reveal_button()
    {
        var page = await LoadPageAsync();
        var field = page.Fields[0];

        var newButton = await PasswordBoxOf(field).ReplaceTemplateAsync(RevealButtonOf(field));
        await ClickAsync(newButton);

        Assert.AreEqual(1, page.UnlockRuns, "The reveal button of the new template does not unlock the data.");
    }

    [TestMethod]
    public async Task Replacing_the_template_of_the_password_box_must_unhook_the_old_reveal_button()
    {
        var page = await LoadPageAsync();
        var field = page.Fields[0];
        var oldButton = RevealButtonOf(field);

        await PasswordBoxOf(field).ReplaceTemplateAsync(oldButton);
        await ClickAsync(oldButton);

        Assert.AreEqual(0, page.UnlockRuns, "The reveal button of the old template still unlocks the data.");
    }

    [TestMethod]
    public async Task Replacing_the_template_of_the_password_box_must_keep_the_state_of_the_reveal_button()
    {
        var page = await LoadPageAsync();
        var field = page.Fields[0];
        await page.SetAccessAsync(SensitiveDataAccess.Unlocked);
        await ClickAsync(RevealButtonOf(field));

        var newButton = await PasswordBoxOf(field).ReplaceTemplateAsync(RevealButtonOf(field));

        Assert.AreEqual(HideGlyph, newButton.Content, "The new template does not show that the value is visible.");
        Assert.AreEqual(PasswordRevealMode.Visible, RevealModeOf(field));
    }

    /// <summary>
    /// A page whose fields all show its sensitive data. It sets the access and <see cref="SensitivePasswordBox.IsRevealAll"/> of every field, the way a view model binds them to all of them, and it is the unlock command of the fields: the command counts its runs and starts the verification, which the test ends with <see cref="SetAccessAsync"/>.
    /// </summary>
    private sealed class TestPage(SensitivePasswordBox[] fields) : ICommand
    {
        public SensitivePasswordBox[] Fields => fields;

        public int UnlockRuns { get; private set; }

        public bool CanUnlock { get; set; } = true;

        // CanUnlock does not change while a field listens.
        event EventHandler? ICommand.CanExecuteChanged { add { } remove { } }

        public async Task SetAccessAsync(SensitiveDataAccess access)
        {
            SetAccess(access);
            await UIHelper.WaitForIdle();
        }

        public async Task SetRevealAllAsync(bool isRevealAll)
        {
            foreach (var field in fields)
            {
                field.IsRevealAll = isRevealAll;
            }

            await UIHelper.WaitForIdle();
        }

        bool ICommand.CanExecute(object? parameter) => CanUnlock;

        void ICommand.Execute(object? parameter)
        {
            UnlockRuns++;
            SetAccess(SensitiveDataAccess.Unlocking);
        }

        private void SetAccess(SensitiveDataAccess access)
        {
            foreach (var field in fields)
            {
                field.Access = access;
            }
        }
    }

    private static async Task<TestPage> LoadPageAsync(int fieldCount = 1)
    {
        var fields = Enumerable.Range(0, fieldCount).Select(_ => new SensitivePasswordBox { Password = Secret }).ToArray();
        var page = new TestPage(fields);
        var panel = new StackPanel();
        foreach (var field in fields)
        {
            field.UnlockCommand = page;
            panel.Children.Add(field);
        }

        await UIHelper.Load(panel);
        return page;
    }

    /// <summary>
    /// Clicks the button the way a user does: the automation peer raises <see cref="Microsoft.UI.Xaml.Controls.Primitives.ButtonBase.Click"/> and refuses a disabled button.
    /// </summary>
    private static async Task ClickAsync(Button button)
    {
        new ButtonAutomationPeer(button).Invoke();
        await UIHelper.WaitForIdle();
    }

    /// <summary>
    /// Records every value that <see cref="SensitivePasswordBox.Password"/> takes from now on, as a two-way binding would see them.
    /// </summary>
    private static List<string> RecordPasswords(SensitivePasswordBox field)
    {
        var passwords = new List<string>();
        field.RegisterPropertyChangedCallback(SensitivePasswordBox.PasswordProperty, (_, _) => passwords.Add(field.Password));
        return passwords;
    }

    private static PasswordBox PasswordBoxOf(SensitivePasswordBox field) =>
        field.FindDescendant<PasswordBox>() ?? throw new InvalidOperationException("The template of the field has no password box.");

    private static PasswordRevealMode RevealModeOf(SensitivePasswordBox field) => PasswordBoxOf(field).PasswordRevealMode;

    private static Button RevealButtonOf(SensitivePasswordBox field) =>
        PasswordBoxOf(field).FindDescendant("SensitiveRevealButton") as Button ?? throw new InvalidOperationException("The template of the password box has no reveal button.");
}
