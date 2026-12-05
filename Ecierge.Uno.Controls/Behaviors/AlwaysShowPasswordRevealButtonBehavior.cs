namespace Ecierge.Uno.Behaviors;

using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.Xaml.Interactivity;

/// <summary>
/// Keeps the <see cref="PasswordBox"/> reveal button visible whenever
/// <see cref="PasswordBox.PasswordRevealMode"/> is not <see cref="PasswordRevealMode.Hidden"/>,
/// and toggles between <see cref="PasswordRevealMode.Peek"/> and <see cref="PasswordRevealMode.Visible"/> on click.
/// </summary>
public class AlwaysShowPasswordRevealButtonBehavior : Behavior<PasswordBox>
{
    private const string RevealButtonElementName = "RevealButton";
    private long revealModeCallbackToken;
    private bool isRevealModeCallbackRegistered;
    private ButtonBase? revealButton;

    /// <summary>
    /// Subscribes to <see cref="FrameworkElement.Loaded"/> and to changes of
    /// <see cref="PasswordBox.PasswordRevealMode"/> so the reveal button stays in sync.
    /// </summary>
    protected override void OnAttached()
    {
        base.OnAttached();

        AssociatedObject.Loaded += OnLoaded;

        revealModeCallbackToken = AssociatedObject.RegisterPropertyChangedCallback(
            PasswordBox.PasswordRevealModeProperty, OnPasswordRevealModeChanged);
        isRevealModeCallbackRegistered = true;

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
        }

        DetachRevealButton();

        base.OnDetaching();
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => UpdateRevealButtonVisibility();

    private void OnPasswordRevealModeChanged(DependencyObject sender, DependencyProperty dp) => UpdateRevealButtonVisibility();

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
            revealButton = null;
        }
    }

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
