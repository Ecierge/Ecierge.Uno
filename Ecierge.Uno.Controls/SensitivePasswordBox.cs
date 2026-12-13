using System.Windows.Input;

using CommunityToolkit.WinUI;

using Microsoft.UI.Xaml.Controls.Primitives;

namespace Ecierge.Uno.Controls;

/// <summary>
/// A password field for sensitive data that shows its value only after the data was unlocked, for example by Windows Hello, Face ID or a fingerprint.
/// </summary>
/// <remarks>
/// <para>The built-in reveal button of <see cref="PasswordBox"/> shows the value as soon as it is pressed, before any verification can run. So the inner password box of this control (the <c>PasswordBox</c> template part) has a copy of the default template whose reveal button is a plain <see cref="SensitivePasswordBoxRevealButton"/>, and the control sets <see cref="PasswordBox.PasswordRevealMode"/> of the inner password box itself:</para>
/// <list type="bullet">
/// <item><description>While <see cref="Access"/> is <see cref="SensitiveDataAccess.Locked"/>, the button runs <see cref="UnlockCommand"/>, and the field shows its value once <see cref="Access"/> becomes <see cref="SensitiveDataAccess.Unlocked"/>. Another field that unlocks the same data does not show the value of this one.</description></item>
/// <item><description>While <see cref="Access"/> is <see cref="SensitiveDataAccess.Unlocking"/>, the button is disabled.</description></item>
/// <item><description>While <see cref="Access"/> is <see cref="SensitiveDataAccess.Unlocked"/>, the button shows or hides the value.</description></item>
/// <item><description><see cref="IsRevealAll"/> shows or hides the values of all the fields bound to it at once, while the data is unlocked. Turning it off while the data unlocks also withdraws a reveal that the button of a field asked for.</description></item>
/// <item><description>While <see cref="CanView"/> is <see langword="false"/>, the value stays hidden and the button is collapsed.</description></item>
/// <item><description>While <see cref="IsReadOnly"/> is <see langword="true"/>, the button works as before, but what the user enters is undone.</description></item>
/// </list>
/// <para>The reveal button is a tab stop, so the keyboard can use it too. When an unlock disables the button while it has the focus, the focus goes back to the password box.</para>
/// <para>When the data is locked again or the user may no longer view it, the field forgets that its button showed the value: only <see cref="IsRevealAll"/> shows it after the next unlock.</para>
/// <para>The template of the inner password box (the <c>SensitivePasswordBoxPasswordBoxStyle</c> resource) has the reveal button <c>SensitiveRevealButton</c> and the visual state group <c>RevealStates</c> with the states <c>Masked</c>, <c>Unlocking</c>, <c>Revealed</c> and <c>NotViewable</c>. The tooltip and the accessible name of the button are the <c>SensitivePasswordBoxShowText</c> and <c>SensitivePasswordBoxHideText</c> resources.</para>
/// </remarks>
[TemplatePart(Name = PartPasswordBox, Type = typeof(PasswordBox))]
public sealed partial class SensitivePasswordBox : Control
{
    private const string PartPasswordBox = "PasswordBox";

    // The reveal button and the states are in the template of the inner password box (SensitivePasswordBoxPasswordBoxStyle).
    private const string RevealButtonName = "SensitiveRevealButton";
    private const string MaskedState = "Masked";
    private const string UnlockingState = "Unlocking";
    private const string RevealedState = "Revealed";
    private const string NotViewableState = "NotViewable";

    private PasswordBox? passwordBox;
    private long passwordBoxTemplateCallbackToken;
    private ButtonBase? revealButton;

    // The button of this field showed the value, or IsRevealAll did.
    private bool isRevealed;

    // The button of this field asked to unlock the data, so the field shows its value once the data is unlocked.
    private bool isRevealRequested;

    #region Header

    /// <summary>
    /// Identifies the <see cref="Header"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty HeaderProperty =
        DependencyProperty.Register(nameof(Header), typeof(object), typeof(SensitivePasswordBox),
            new PropertyMetadata(null));

    /// <summary>
    /// Gets or sets the header of the field.
    /// </summary>
    public object? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    #endregion Header

    #region PlaceholderText

    /// <summary>
    /// Identifies the <see cref="PlaceholderText"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty PlaceholderTextProperty =
        DependencyProperty.Register(nameof(PlaceholderText), typeof(string), typeof(SensitivePasswordBox),
            new PropertyMetadata(string.Empty));

    /// <summary>
    /// Gets or sets the text shown while the field is empty.
    /// </summary>
    public string PlaceholderText
    {
        get => (string)GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    #endregion PlaceholderText

    #region Description

    /// <summary>
    /// Identifies the <see cref="Description"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty DescriptionProperty =
        DependencyProperty.Register(nameof(Description), typeof(object), typeof(SensitivePasswordBox),
            new PropertyMetadata(null));

    /// <summary>
    /// Gets or sets the description shown below the field.
    /// </summary>
    public object? Description
    {
        get => GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    #endregion Description

    #region Password

    /// <summary>
    /// Identifies the <see cref="Password"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty PasswordProperty =
        DependencyProperty.Register(nameof(Password), typeof(string), typeof(SensitivePasswordBox),
            new PropertyMetadata(string.Empty, OnPasswordChanged));

    /// <summary>
    /// Gets or sets the sensitive value of the field.
    /// </summary>
    public string Password
    {
        get => (string)GetValue(PasswordProperty);
        set => SetValue(PasswordProperty, value);
    }

    /// <summary>
    /// Copies the new <see cref="Password"/> to the inner password box.
    /// </summary>
    private static void OnPasswordChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SensitivePasswordBox { passwordBox: { } box })
        {
            var password = e.NewValue as string ?? string.Empty;
            // Writing the same value back would move the caret while the user types.
            if (box.Password != password)
            {
                box.Password = password;
            }
        }
    }

    #endregion Password

    #region Access

    /// <summary>
    /// Identifies the <see cref="Access"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty AccessProperty =
        DependencyProperty.Register(nameof(Access), typeof(SensitiveDataAccess), typeof(SensitivePasswordBox),
            new PropertyMetadata(SensitiveDataAccess.Locked, OnAccessChanged));

    /// <summary>
    /// Gets or sets the access of the user to the sensitive data of the page. The default is <see cref="SensitiveDataAccess.Locked"/>.
    /// </summary>
    public SensitiveDataAccess Access
    {
        get => (SensitiveDataAccess)GetValue(AccessProperty);
        set => SetValue(AccessProperty, value);
    }

    /// <summary>
    /// Shows the value once the data that the button of this field asked for is unlocked, and hides it again when the data is locked.
    /// </summary>
    private static void OnAccessChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not SensitivePasswordBox control)
        {
            return;
        }

        switch ((SensitiveDataAccess)e.NewValue)
        {
            case SensitiveDataAccess.Unlocked when control.isRevealRequested:
                control.isRevealRequested = false;
                control.isRevealed = true;
                break;
            // An unlock that ends locked was cancelled or failed.
            case SensitiveDataAccess.Locked:
                control.ForgetReveal();
                break;
        }

        control.UpdateRevealState(useTransitions: true);
    }

    #endregion Access

    #region CanView

    /// <summary>
    /// Identifies the <see cref="CanView"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty CanViewProperty =
        DependencyProperty.Register(nameof(CanView), typeof(bool), typeof(SensitivePasswordBox),
            new PropertyMetadata(true, OnCanViewChanged));

    /// <summary>
    /// Gets or sets a value indicating whether the user may view the value at all. Without it the value stays hidden and the field has no reveal button. The default is <see langword="true"/>.
    /// </summary>
    public bool CanView
    {
        get => (bool)GetValue(CanViewProperty);
        set => SetValue(CanViewProperty, value);
    }

    /// <summary>
    /// Hides the value and the button when the user may no longer view the value, and shows the button again when the user may.
    /// </summary>
    private static void OnCanViewChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not SensitivePasswordBox control)
        {
            return;
        }

        if (!(bool)e.NewValue)
        {
            control.ForgetReveal();
        }

        control.UpdateRevealState(useTransitions: true);
    }

    #endregion CanView

    #region IsReadOnly

    /// <summary>
    /// Identifies the <see cref="IsReadOnly"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty IsReadOnlyProperty =
        DependencyProperty.Register(nameof(IsReadOnly), typeof(bool), typeof(SensitivePasswordBox),
            new PropertyMetadata(false));

    /// <summary>
    /// Gets or sets a value indicating whether the user cannot change the value. The reveal button of a read-only field still unlocks, shows and hides the value, unlike the button of a disabled field. The default is <see langword="false"/>.
    /// </summary>
    /// <remarks>
    /// <see cref="PasswordBox"/> has no read-only mode, so the field puts <see cref="Password"/> back into the inner password box after every change that the user makes there. <see cref="Password"/> never gets the entered value, and setting <see cref="Password"/> itself still changes the field.
    /// </remarks>
    public bool IsReadOnly
    {
        get => (bool)GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    #endregion IsReadOnly

    #region IsRevealAll

    /// <summary>
    /// Identifies the <see cref="IsRevealAll"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty IsRevealAllProperty =
        DependencyProperty.Register(nameof(IsRevealAll), typeof(bool), typeof(SensitivePasswordBox),
            new PropertyMetadata(false, OnIsRevealAllChanged));

    /// <summary>
    /// Gets or sets a value indicating whether the values of all the sensitive fields of the page are shown, for example by a "Show all" toggle. Turning it on or off shows or hides the value of the field; the value is visible only while the data is unlocked.
    /// </summary>
    public bool IsRevealAll
    {
        get => (bool)GetValue(IsRevealAllProperty);
        set => SetValue(IsRevealAllProperty, value);
    }

    /// <summary>
    /// Shows or hides the value when <see cref="IsRevealAll"/> changes.
    /// </summary>
    private static void OnIsRevealAllChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SensitivePasswordBox control)
        {
            control.isRevealed = (bool)e.NewValue;
            // The newer choice wins over a request of the button that still waits for the unlock.
            control.isRevealRequested = false;
            control.UpdateRevealState(useTransitions: true);
        }
    }

    #endregion IsRevealAll

    #region UnlockCommand

    /// <summary>
    /// Identifies the <see cref="UnlockCommand"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty UnlockCommandProperty =
        DependencyProperty.Register(nameof(UnlockCommand), typeof(ICommand), typeof(SensitivePasswordBox),
            new PropertyMetadata(null));

    /// <summary>
    /// Gets or sets the command that unlocks the sensitive data of the page. The reveal button runs it, without a parameter, while <see cref="Access"/> is <see cref="SensitiveDataAccess.Locked"/>; the command moves <see cref="Access"/> through <see cref="SensitiveDataAccess.Unlocking"/> to <see cref="SensitiveDataAccess.Unlocked"/>, or back to <see cref="SensitiveDataAccess.Locked"/> when the verification fails.
    /// </summary>
    public ICommand? UnlockCommand
    {
        get => (ICommand?)GetValue(UnlockCommandProperty);
        set => SetValue(UnlockCommandProperty, value);
    }

    #endregion UnlockCommand

    /// <summary>
    /// Initializes a new instance of the <see cref="SensitivePasswordBox"/> class.
    /// </summary>
    public SensitivePasswordBox()
    {
        DefaultStyleKey = typeof(SensitivePasswordBox);
    }

    /// <inheritdoc />
    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        DetachTemplateParts();

        passwordBox = GetTemplateChild(PartPasswordBox) as PasswordBox;
        if (passwordBox is not null)
        {
            passwordBox.Password = Password ?? string.Empty;
            passwordBox.PasswordChanged += OnPasswordBoxPasswordChanged;
            passwordBox.Loaded += OnPasswordBoxLoaded;
            passwordBoxTemplateCallbackToken = passwordBox.RegisterPropertyChangedCallback(TemplateProperty, OnPasswordBoxTemplateChanged);

            // The reveal button is in the template of the inner password box, which is otherwise applied only on its first layout.
            passwordBox.ApplyTemplate();
            AttachRevealButton();
        }

        UpdateRevealState(useTransitions: false);
    }

    /// <summary>
    /// Subscribes to the reveal button in the template that the inner password box has now, once that template is applied, instead of the button found before.
    /// </summary>
    private void AttachRevealButton()
    {
        var button = passwordBox?.FindDescendant(RevealButtonName) as ButtonBase;
        if (ReferenceEquals(button, revealButton))
        {
            return;
        }

        DetachRevealButton();
        revealButton = button;
        if (revealButton is not null)
        {
            revealButton.Click += OnRevealButtonClick;
        }
    }

    /// <summary>
    /// Unsubscribes from the reveal button found last.
    /// </summary>
    private void DetachRevealButton()
    {
        if (revealButton is not null)
        {
            revealButton.Click -= OnRevealButtonClick;
            revealButton = null;
        }
    }

    /// <summary>
    /// Unsubscribes from the parts of the previous template.
    /// </summary>
    private void DetachTemplateParts()
    {
        if (passwordBox is not null)
        {
            passwordBox.PasswordChanged -= OnPasswordBoxPasswordChanged;
            passwordBox.Loaded -= OnPasswordBoxLoaded;
            passwordBox.UnregisterPropertyChangedCallback(TemplateProperty, passwordBoxTemplateCallbackToken);
            passwordBox = null;
        }

        DetachRevealButton();
    }

    /// <summary>
    /// Finds the reveal button if the template of the inner password box was not applied before, and puts that template into the current state.
    /// </summary>
    private void OnPasswordBoxLoaded(object sender, RoutedEventArgs e)
    {
        AttachRevealButton();
        UpdateRevealState(useTransitions: false);
    }

    /// <summary>
    /// Moves to the reveal button of the new template of the inner password box, and puts that template into the current state.
    /// </summary>
    private void OnPasswordBoxTemplateChanged(DependencyObject sender, DependencyProperty dp)
    {
        // A box that stays loaded raises no Loaded event for its new template, which is otherwise applied only on its next layout.
        passwordBox?.ApplyTemplate();
        AttachRevealButton();
        UpdateRevealState(useTransitions: false);
    }

    /// <summary>
    /// Copies what the user typed to <see cref="Password"/>, or undoes it in a read-only field.
    /// </summary>
    private void OnPasswordBoxPasswordChanged(object sender, RoutedEventArgs e)
    {
        var password = Password ?? string.Empty;
        if (passwordBox is null || password == passwordBox.Password)
        {
            return;
        }

        if (IsReadOnly)
        {
            // Typing, pasting and input methods all end up here, so nothing has to be blocked on its way in.
            passwordBox.Password = password;
        }
        else
        {
            Password = passwordBox.Password;
        }
    }

    /// <summary>
    /// Asks to unlock the data while it is locked, and shows or hides the value while it is unlocked.
    /// </summary>
    private void OnRevealButtonClick(object sender, RoutedEventArgs e)
    {
        if (!CanView)
        {
            return;
        }

        switch (Access)
        {
            case SensitiveDataAccess.Unlocked:
                isRevealed = !isRevealed;
                UpdateRevealState(useTransitions: true);
                break;
            case SensitiveDataAccess.Locked when UnlockCommand is { } command && command.CanExecute(null):
                // Set before the command runs: it can unlock the data before it returns.
                isRevealRequested = true;
                command.Execute(null);
                break;
        }
    }

    /// <summary>
    /// Forgets that the button of this field showed the value or asked to unlock the data; only <see cref="IsRevealAll"/> shows the value after the next unlock.
    /// </summary>
    private void ForgetReveal()
    {
        isRevealRequested = false;
        isRevealed = IsRevealAll;
    }

    /// <summary>
    /// Shows or hides the value in the inner password box and puts its template into the state of the reveal button.
    /// </summary>
    private void UpdateRevealState(bool useTransitions)
    {
        if (passwordBox is null)
        {
            return;
        }

        var access = Access;
        var isVisible = CanView && access == SensitiveDataAccess.Unlocked && isRevealed;
        passwordBox.PasswordRevealMode = isVisible ? PasswordRevealMode.Visible : PasswordRevealMode.Hidden;

        var state = !CanView ? NotViewableState
            : access == SensitiveDataAccess.Unlocking ? UnlockingState
            : isVisible ? RevealedState
            : MaskedState;

        // Disabling the focused button would hand the focus to the next control of the page.
        if (state == UnlockingState && revealButton is { FocusState: not FocusState.Unfocused } button)
        {
            passwordBox.Focus(button.FocusState);
        }

        VisualStateManager.GoToState(passwordBox, state, useTransitions);
    }
}
