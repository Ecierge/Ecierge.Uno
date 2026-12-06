namespace Ecierge.Uno.App.Presentation;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

public sealed partial class MainPage : Page
{
    public MainPage()
    {
        this.InitializeComponent();
    }

    /// <summary>
    /// Allows the password to be revealed with the reveal button, or hides the button, for the password box of the sample.
    /// </summary>
    public static PasswordRevealMode ToRevealMode(bool? allowReveal) =>
        allowReveal == true ? PasswordRevealMode.Peek : PasswordRevealMode.Hidden;
}
