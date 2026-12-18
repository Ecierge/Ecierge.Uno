namespace Ecierge.Uno.App.RuntimeTests;

using System;
using System.Linq;
#if __WASM__
using System.Reflection;
#endif
using System.Threading.Tasks;

using Ecierge.Uno.Behaviors;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Xaml.Interactivity;

using Windows.Foundation;

#if __WASM__
using global::Uno.Foundation;
#endif
using global::Uno.UI.RuntimeTests;

/// <summary>
/// The reveal button of a <see cref="PasswordBox"/> that carries <see cref="AlwaysShowPasswordRevealButtonBehavior"/>: when it shows, what invoking it does, and what the pointer does to a password it revealed.
/// </summary>
/// <remarks>
/// The tests with a pointer inject mouse input, and the tests of the revealed password read it from the text block that the Skia head draws it with, or from the input element that the browser head draws it with.
/// The Windows head can do neither (its injector drives the real pointer of the desktop, and the native control draws the password itself), so those tests report inconclusive there.
/// </remarks>
[TestClass]
[RunsOnUIThread]
public sealed class AlwaysShowPasswordRevealButtonBehaviorTests
{
    private const string Password = "secret1";

    [TestMethod]
    public async Task Peek_mode_must_show_the_reveal_button_of_a_box_without_focus()
    {
        var (_, button) = await LoadAsync(PasswordRevealMode.Peek);

        Assert.AreEqual(Visibility.Visible, button.Visibility);
        Assert.IsTrue(WidthOf(button) > 0, "The reveal button has no width.");
    }

    [TestMethod]
    public async Task Hidden_mode_must_collapse_the_reveal_button()
    {
        var (_, button) = await LoadAsync(PasswordRevealMode.Hidden);

        Assert.AreEqual(Visibility.Collapsed, button.Visibility);
        Assert.AreEqual(0d, WidthOf(button));
    }

    [TestMethod]
    public async Task Leaving_Hidden_mode_must_show_the_reveal_button_again()
    {
        var (box, button) = await LoadAsync(PasswordRevealMode.Hidden);

        box.PasswordRevealMode = PasswordRevealMode.Peek;
        await UIHelper.WaitForIdle();

        Assert.AreEqual(Visibility.Visible, button.Visibility);
        Assert.IsTrue(WidthOf(button) > 0, "The reveal button has no width.");
    }

    [TestMethod]
    public async Task Hidden_mode_set_after_typing_must_keep_the_reveal_button_collapsed_while_typing_goes_on()
    {
        var (box, button) = await LoadTypedAsync();

        box.PasswordRevealMode = PasswordRevealMode.Hidden;
        await UIHelper.WaitForIdle();

        Assert.AreEqual(Visibility.Collapsed, button.Visibility, "The visual state of the focused box shows the reveal button of a box that must not reveal.");
        Assert.AreEqual(0d, WidthOf(button));

        box.Password += "x";
        await UIHelper.WaitForIdle();

        Assert.AreEqual(Visibility.Collapsed, button.Visibility, "Typing into a hidden box showed the reveal button again.");
        Assert.AreEqual(0d, WidthOf(button));
    }

    [TestMethod]
    public async Task Invoking_the_reveal_button_must_toggle_between_Peek_and_Visible()
    {
        var (box, button) = await LoadAsync(PasswordRevealMode.Peek);

        Invoke(button);
        Assert.AreEqual(PasswordRevealMode.Visible, box.PasswordRevealMode);

        Invoke(button);
        Assert.AreEqual(PasswordRevealMode.Peek, box.PasswordRevealMode);
    }

    [TestMethod]
    public async Task Detached_behavior_must_leave_the_mode_alone_when_the_reveal_button_is_invoked()
    {
        var (box, button) = await LoadAsync(PasswordRevealMode.Peek);
        Interaction.GetBehaviors(box).Clear();

        Invoke(button);

        Assert.AreEqual(PasswordRevealMode.Peek, box.PasswordRevealMode);
    }

    [TestMethod]
    public async Task Replacing_the_template_of_a_loaded_box_must_hook_up_the_new_reveal_button()
    {
        var (box, oldButton) = await LoadAsync(PasswordRevealMode.Peek);

        var newButton = await box.ReplaceTemplateAsync(oldButton);

        Assert.AreEqual(Visibility.Visible, newButton.Visibility, "The reveal button of the new template is not shown.");
        Invoke(newButton);
        Assert.AreEqual(PasswordRevealMode.Visible, box.PasswordRevealMode, "The reveal button of the new template does not toggle the mode.");
    }

    [TestMethod]
    public async Task Replacing_the_template_of_a_loaded_box_must_unhook_the_old_reveal_button()
    {
        var (box, oldButton) = await LoadAsync(PasswordRevealMode.Peek);

        await box.ReplaceTemplateAsync(oldButton);
        Invoke(oldButton);

        Assert.AreEqual(PasswordRevealMode.Peek, box.PasswordRevealMode, "The reveal button of the old template still toggles the mode.");
    }

    [TestMethod]
    public async Task Clicking_the_reveal_button_must_switch_Peek_to_Visible_and_reveal_the_password()
    {
        var pointer = RequirePointerInput();
        var (box, button) = await LoadAsync(PasswordRevealMode.Peek);
        try
        {
            pointer.Tap(button);
            await UIHelper.WaitForIdle();

            Assert.AreEqual(PasswordRevealMode.Visible, box.PasswordRevealMode);
            Assert.AreEqual(Password, DisplayedText(box), "The click released the pointer, and that obscured the password that the mode keeps visible.");
        }
        finally
        {
            pointer.CleanupPointers();
        }
    }

    [TestMethod]
    public async Task Moving_the_pointer_off_the_reveal_button_must_keep_a_clicked_password_revealed()
    {
        var pointer = RequirePointerInput();
        var (box, button) = await LoadAsync(PasswordRevealMode.Peek);
        try
        {
            pointer.Tap(button);
            await UIHelper.WaitForIdle();

            MovePointerAway(pointer);
            await UIHelper.WaitForIdle();

            Assert.AreEqual(PasswordRevealMode.Visible, box.PasswordRevealMode);
            Assert.AreEqual(Password, DisplayedText(box), "The pointer leaving the reveal button obscured a password that the mode keeps visible.");
        }
        finally
        {
            pointer.CleanupPointers();
        }
    }

    [TestMethod]
    public async Task Releasing_the_pointer_off_the_reveal_button_of_a_visible_password_must_keep_it_revealed()
    {
        var pointer = RequirePointerInput();
        var (box, button) = await LoadAsync(PasswordRevealMode.Visible);
        var eye = Center(button);
        try
        {
            pointer.InjectMouseInput(pointer.Mouse.MoveTo(eye.X, eye.Y));
            pointer.InjectMouseInput(pointer.Mouse.Press());
            MovePointerAway(pointer);
            pointer.InjectMouseInput(pointer.Mouse.Release());
            await UIHelper.WaitForIdle();

            Assert.AreEqual(PasswordRevealMode.Visible, box.PasswordRevealMode);
            Assert.AreEqual(Password, DisplayedText(box), "Releasing the pointer off the reveal button obscured a password that the mode keeps visible.");
        }
        finally
        {
            pointer.CleanupPointers();
        }
    }

    [TestMethod]
    public async Task Clicking_the_reveal_button_of_a_visible_password_must_return_to_Peek_and_obscure_the_password()
    {
        var pointer = RequirePointerInput();
        var (box, button) = await LoadAsync(PasswordRevealMode.Peek);
        try
        {
            pointer.Tap(button);
            await UIHelper.WaitForIdle();
            pointer.Tap(button);
            await UIHelper.WaitForIdle();
            MovePointerAway(pointer);
            await UIHelper.WaitForIdle();

            Assert.AreEqual(PasswordRevealMode.Peek, box.PasswordRevealMode);
            Assert.AreNotEqual(Password, DisplayedText(box));
        }
        finally
        {
            pointer.CleanupPointers();
        }
    }

    [TestMethod]
    public Task Moving_the_pointer_off_the_reveal_button_of_a_reloaded_box_must_keep_a_clicked_password_revealed() =>
        ClickAndMovePointerAwayAfterReloadAsync(inBehaviorCollection: true);

    [TestMethod]
    public Task Moving_the_pointer_off_the_reveal_button_of_a_reloaded_box_must_keep_a_clicked_password_revealed_when_the_behavior_stays_attached() =>
        ClickAndMovePointerAwayAfterReloadAsync(inBehaviorCollection: false);

    [TestMethod]
    public async Task Restoring_a_revealed_password_must_not_overwrite_a_Hidden_mode_that_the_app_sets()
    {
        var pointer = RequirePointerInput();
        var (box, button) = await LoadAsync(PasswordRevealMode.Visible);
        var eye = Center(button);

        // The app answers every switch to Peek with Hidden, as a policy that allows no peeking would
        box.RegisterPropertyChangedCallback(PasswordBox.PasswordRevealModeProperty, (_, _) =>
        {
            if (box.PasswordRevealMode == PasswordRevealMode.Peek) box.PasswordRevealMode = PasswordRevealMode.Hidden;
        });
        try
        {
            pointer.InjectMouseInput(pointer.Mouse.MoveTo(eye.X, eye.Y));
            pointer.InjectMouseInput(pointer.Mouse.Press());
            MovePointerAway(pointer);
            pointer.InjectMouseInput(pointer.Mouse.Release());
            await UIHelper.WaitForIdle();

            Assert.AreEqual(PasswordRevealMode.Hidden, box.PasswordRevealMode, "The restoration overwrote the mode that the app chose in reaction to Peek.");
            Assert.AreEqual(Visibility.Collapsed, button.Visibility, "The reveal button of a box in Hidden mode is shown.");
            Assert.AreNotEqual(Password, DisplayedText(box), "A box in Hidden mode shows its password.");
        }
        finally
        {
            pointer.CleanupPointers();
        }
    }

    [TestMethod]
    public async Task Pressing_where_the_reveal_button_was_must_not_reveal_the_password_of_a_box_that_became_hidden()
    {
        var pointer = RequirePointerInput();
        var (box, button) = await LoadTypedAsync();
        var eye = Center(button);
        box.PasswordRevealMode = PasswordRevealMode.Hidden;
        await UIHelper.WaitForIdle();
        try
        {
            pointer.InjectMouseInput(pointer.Mouse.MoveTo(eye.X, eye.Y));
            pointer.InjectMouseInput(pointer.Mouse.Press());
            await UIHelper.WaitForIdle();

            Assert.AreNotEqual(Password, DisplayedText(box), "A box in Hidden mode revealed its password.");
        }
        finally
        {
            pointer.CleanupPointers();
        }
    }

    /// <summary>
    /// Loads a box with the behavior.
    /// </summary>
    /// <param name="inBehaviorCollection">
    /// Whether the behavior sits in the behavior collection of the box, as in XAML, which detaches it when the box unloads and attaches it again when the box loads;
    /// otherwise the behavior is attached directly and stays attached while the box is unloaded.
    /// </param>
    private static async Task<(PasswordBox Box, ButtonBase RevealButton)> LoadAsync(PasswordRevealMode mode, string password = Password, bool inBehaviorCollection = true)
    {
        var box = new PasswordBox { Width = 300, Password = password, PasswordRevealMode = mode };
        var behavior = new AlwaysShowPasswordRevealButtonBehavior();
        if (inBehaviorCollection) Interaction.GetBehaviors(box).Add(behavior);
        else behavior.Attach(box);

        // The padding leaves room around the box for the pointer to leave it.
        await UIHelper.Load(new Border { Padding = new Thickness(80), Child = box });
        await UIHelper.WaitForIdle();
        return (box, UIHelper.GetChild<ButtonBase>("RevealButton", box));
    }

    /// <summary>
    /// Loads a box the way a sign-in form starts: empty, in Peek mode and focused, and types the password into it, which makes the visual state of the box show its reveal button.
    /// </summary>
    private static async Task<(PasswordBox Box, ButtonBase RevealButton)> LoadTypedAsync()
    {
        var loaded = await LoadAsync(PasswordRevealMode.Peek, password: string.Empty);
        loaded.Box.Focus(FocusState.Programmatic);
        await UIHelper.WaitForIdle();

        loaded.Box.Password = Password;
        await UIHelper.WaitForIdle();
        if (ButtonStateOf(loaded.Box) != "ButtonVisible") Assert.Inconclusive("Typing into the focused box does not show the reveal button through the visual state of the box on this head.");

        return loaded;
    }

    /// <summary>
    /// Takes the box out of the visual tree and puts it back, which unloads it and loads it again, and returns its reveal button.
    /// </summary>
    private static async Task<ButtonBase> ReloadAsync(PasswordBox box)
    {
        var host = (Border)box.Parent;

        host.Child = null;
        await UIHelper.WaitForIdle();
        host.Child = box;
        await UIHelper.WaitForIdle();

        Assert.IsTrue(box.IsLoaded, "The box was not loaded again.");
        return UIHelper.GetChild<ButtonBase>("RevealButton", box);
    }

    /// <summary>
    /// Loads a box in Peek mode, loads it again, clicks its reveal button and moves the pointer off it, and checks that the clicked password stays revealed.
    /// </summary>
    /// <remarks>
    /// Uno registers the handlers that obscure the password again each time the box loads, so the behavior has to be behind them again after the box loaded again.
    /// </remarks>
    private static async Task ClickAndMovePointerAwayAfterReloadAsync(bool inBehaviorCollection)
    {
        var pointer = RequirePointerInput();
        var (box, _) = await LoadAsync(PasswordRevealMode.Peek, inBehaviorCollection: inBehaviorCollection);
        var button = await ReloadAsync(box);
        try
        {
            pointer.Tap(button);
            await UIHelper.WaitForIdle();

            MovePointerAway(pointer);
            await UIHelper.WaitForIdle();

            Assert.AreEqual(PasswordRevealMode.Visible, box.PasswordRevealMode);
            Assert.AreEqual(Password, DisplayedText(box), "The pointer leaving the reveal button of a box that was loaded again obscured a password that the mode keeps visible.");
        }
        finally
        {
            pointer.CleanupPointers();
        }
    }

    /// <summary>
    /// The width the element asks for after a layout pass: the layout runs after a change of the visibility, not with it.
    /// </summary>
    /// <remarks>
    /// The browser head keeps the <see cref="FrameworkElement.ActualWidth"/> of an element that collapses after it was shown, so this reads the desired size instead.
    /// </remarks>
    private static double WidthOf(FrameworkElement element)
    {
        element.UpdateLayout();
        return element.DesiredSize.Width;
    }

    private static string? ButtonStateOf(PasswordBox box) =>
        VisualStateManager.GetVisualStateGroups((FrameworkElement)VisualTreeHelper.GetChild(box, 0)).SingleOrDefault(group => group.Name == "ButtonStates")?.CurrentState?.Name;

    /// <summary>
    /// Clicks the button the way a keyboard or a screen reader does, without a pointer.
    /// </summary>
    private static void Invoke(ButtonBase button)
    {
        var peer = FrameworkElementAutomationPeer.CreatePeerForElement(button);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
    }

    internal static InputInjectorHelper RequirePointerInput()
    {
#if WINDOWS
        // The injector of Windows drives the real pointer of the desktop, and an unpackaged app is not allowed to use it
        throw new AssertInconclusiveException("The Windows head cannot inject pointer input.");
#else
        try
        {
            return InputInjectorHelper.Current;
        }
        catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException)
        {
            throw new AssertInconclusiveException(exception.Message);
        }
#endif
    }

    private static Point Center(FrameworkElement element) =>
        element.TransformToVisual(null).TransformPoint(new Point(element.ActualWidth / 2, element.ActualHeight / 2));

    /// <summary>
    /// Moves the pointer straight down, out of the reveal button and the box into the padding below them.
    /// </summary>
    /// <remarks>
    /// A relative move is exact; the <c>MoveTo</c> of the injector helper overshoots when it moves left or up along the shorter axis.
    /// </remarks>
    private static void MovePointerAway(InputInjectorHelper pointer) => pointer.InjectMouseInput(pointer.Mouse.MoveBy(0, 120));

    /// <summary>
    /// The text that the head draws in the box: the password, or one mask character per character of it.
    /// </summary>
    /// <remarks>
    /// Every test that reads it injects a pointer first and is skipped by a head that cannot, so a head that draws no text here stopped drawing the password the way this reads it, and that fails the test.
    /// </remarks>
    private static string DisplayedText(PasswordBox box)
    {
        var content = UIHelper.GetChild<FrameworkElement>("ContentElement", box);
#if __WASM__
        // The browser head draws the password with an input element of the page, whose type decides whether the browser masks it
        var view = Assert.ContainsSingle(UIHelper.GetChildren<FrameworkElement>(content).Where(element => element.GetType().Name == "TextBoxView").ToList(), "The box does not draw its password with exactly one input element.");
        var id = typeof(UIElement).GetProperty("HtmlId", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(view)
            ?? throw new AssertInconclusiveException("This version of Uno does not tell which element of the page draws the box.");

        return WebAssemblyRuntime.InvokeJS($$"""(function () { const input = document.getElementById("{{id}}"); return input.type === "password" ? "•".repeat(input.value.length) : input.value; })()""");
#else
        var texts = UIHelper.GetChildren<TextBlock>(content).Select(block => block.Text).Where(text => !string.IsNullOrEmpty(text)).ToList();

        return Assert.ContainsSingle(texts, "The box does not draw its password with exactly one text block.");
#endif
    }
}
