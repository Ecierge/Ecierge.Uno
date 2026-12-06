namespace Ecierge.Uno.Behaviors;

using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
#if HAS_UNO
using Microsoft.UI.Xaml.Input;
#endif
using Microsoft.Xaml.Interactivity;

/// <summary>
/// Keeps the <see cref="PasswordBox"/> reveal button visible whenever
/// <see cref="PasswordBox.PasswordRevealMode"/> is not <see cref="PasswordRevealMode.Hidden"/>,
/// and toggles between <see cref="PasswordRevealMode.Peek"/> and <see cref="PasswordRevealMode.Visible"/> on click.
/// </summary>
/// <remarks>
/// The <see cref="PasswordBox"/> of Uno obscures the password whenever the pointer is released, leaves the reveal button or loses it, in every mode, and a click raises <see cref="ButtonBase.Click"/> before the pointer is released, so the click that made the password visible would obscure it again.
/// On Uno the behavior reveals the password again after each of those events while the mode is <see cref="PasswordRevealMode.Visible"/>, which changes the mode to <see cref="PasswordRevealMode.Peek"/> and back for a moment; native WinUI keeps the password revealed without it.
/// </remarks>
public class AlwaysShowPasswordRevealButtonBehavior : Behavior<PasswordBox>
{
    private const string RevealButtonElementName = "RevealButton";
    private long revealModeCallbackToken;
    private bool isRevealModeCallbackRegistered;
    private long templateCallbackToken;
    private bool isTemplateCallbackRegistered;
    private ButtonBase? revealButton;

#if HAS_UNO
    // The events after which Uno obscures the password
    private static readonly RoutedEvent[] PointerEndedEvents =
    [
        UIElement.PointerReleasedEvent,
        UIElement.PointerExitedEvent,
        UIElement.PointerCanceledEvent,
        UIElement.PointerCaptureLostEvent,
    ];

    private PointerEventHandler? pointerEndedHandler;
    private bool isRestoringReveal;
#endif

    /// <summary>
    /// Subscribes to <see cref="FrameworkElement.Loaded"/> and to changes of
    /// <see cref="PasswordBox.PasswordRevealMode"/> and of the template so the reveal button stays in sync.
    /// </summary>
    protected override void OnAttached()
    {
        base.OnAttached();

        AssociatedObject.Loaded += OnLoaded;

        revealModeCallbackToken = AssociatedObject.RegisterPropertyChangedCallback(
            PasswordBox.PasswordRevealModeProperty, OnPasswordRevealModeChanged);
        isRevealModeCallbackRegistered = true;

        templateCallbackToken = AssociatedObject.RegisterPropertyChangedCallback(
            Control.TemplateProperty, OnTemplateChanged);
        isTemplateCallbackRegistered = true;

        if (AssociatedObject.IsLoaded)
        {
            UpdateRevealButtonVisibility();
        }
    }

    /// <summary>
    /// Unsubscribes from all events registered in <see cref="OnAttached"/> to avoid leaks.
    /// </summary>
    protected override void OnDetaching()
    {
        var passwordBox = AssociatedObject;
        if (passwordBox is not null)
        {
            passwordBox.Loaded -= OnLoaded;

            if (isRevealModeCallbackRegistered)
            {
                passwordBox.UnregisterPropertyChangedCallback(
                    PasswordBox.PasswordRevealModeProperty, revealModeCallbackToken);
                isRevealModeCallbackRegistered = false;
            }

            if (isTemplateCallbackRegistered)
            {
                passwordBox.UnregisterPropertyChangedCallback(
                    Control.TemplateProperty, templateCallbackToken);
                isTemplateCallbackRegistered = false;
            }
        }

        DetachRevealButton();

        base.OnDetaching();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Uno registers its own handlers on the reveal button each time the box loads, and the handlers of the behavior must run after them:
        // a box that was unloaded and loaded again would keep the handlers that the behavior registered before, which now run before the ones of Uno
        DetachRevealButton();
        UpdateRevealButtonVisibility();
    }

    private void OnPasswordRevealModeChanged(DependencyObject sender, DependencyProperty dp)
    {
#if HAS_UNO
        // The change to Peek and back that reveals the password again is not a change of the mode that the app made
        if (isRestoringReveal)
        {
            return;
        }
#endif

        UpdateRevealButtonVisibility();
    }

    private void OnTemplateChanged(DependencyObject sender, DependencyProperty dp)
    {
        var passwordBox = AssociatedObject;
        if (passwordBox is null || !passwordBox.IsLoaded)
        {
            return;
        }

        // A box that stays loaded does not raise Loaded again for its new template, and the template is applied later: apply it now to find the new reveal button
        passwordBox.ApplyTemplate();
        UpdateRevealButtonVisibility();
    }

    private void UpdateRevealButtonVisibility()
    {
        var passwordBox = AssociatedObject;
        if (passwordBox is null || passwordBox.FindDescendant(RevealButtonElementName) is not ButtonBase button)
        {
            DetachRevealButton();
            return;
        }

        if (!ReferenceEquals(revealButton, button))
        {
            DetachRevealButton();
            revealButton = button;
            revealButton.Click += OnRevealButtonClick;
#if HAS_UNO
            // Registered after the handlers of the box, so that they run after them, and for handled events too: the button handles these
            pointerEndedHandler ??= OnRevealButtonPointerEnded;
            foreach (var pointerEndedEvent in PointerEndedEvents)
            {
                revealButton.AddHandler(pointerEndedEvent, pointerEndedHandler, handledEventsToo: true);
            }
#endif
        }

        button.Visibility = passwordBox.PasswordRevealMode == PasswordRevealMode.Hidden
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    /// <summary>
    /// Unsubscribes from the reveal button found last, so that the button of a replaced template no longer calls this behavior.
    /// </summary>
    private void DetachRevealButton()
    {
        if (revealButton is not null)
        {
            revealButton.Click -= OnRevealButtonClick;
#if HAS_UNO
            foreach (var pointerEndedEvent in PointerEndedEvents)
            {
                revealButton.RemoveHandler(pointerEndedEvent, pointerEndedHandler!);
            }
#endif
            revealButton = null;
        }
    }

#if HAS_UNO
    /// <summary>
    /// Reveals the password again after Uno obscured it while the mode is <see cref="PasswordRevealMode.Visible"/>.
    /// </summary>
    /// <remarks>
    /// Uno applies the reveal state of the mode when the mode changes, so a change to <see cref="PasswordRevealMode.Peek"/> and back applies it again.
    /// </remarks>
    private void OnRevealButtonPointerEnded(object sender, PointerRoutedEventArgs e)
    {
        var passwordBox = AssociatedObject;
        if (isRestoringReveal || passwordBox is null || passwordBox.PasswordRevealMode != PasswordRevealMode.Visible)
        {
            return;
        }

        isRestoringReveal = true;
        try
        {
            passwordBox.PasswordRevealMode = PasswordRevealMode.Peek;

            // The app may have chosen another mode in reaction to Peek: that choice stands
            if (passwordBox.PasswordRevealMode == PasswordRevealMode.Peek)
            {
                passwordBox.PasswordRevealMode = PasswordRevealMode.Visible;
            }
        }
        finally
        {
            isRestoringReveal = false;
        }

        // The changes of the mode that the app made meanwhile were not seen while restoring
        UpdateRevealButtonVisibility();
    }
#endif

    private void OnRevealButtonClick(object sender, RoutedEventArgs e)
    {
        var passwordBox = AssociatedObject;

        if (passwordBox is null)
        {
            return;
        }

        if (passwordBox.PasswordRevealMode == PasswordRevealMode.Hidden)
        {
            return;
        }

        passwordBox.PasswordRevealMode = passwordBox.PasswordRevealMode == PasswordRevealMode.Visible
            ? PasswordRevealMode.Peek
            : PasswordRevealMode.Visible;
    }
}
