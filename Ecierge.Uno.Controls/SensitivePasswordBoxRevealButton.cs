using Microsoft.UI.Input;

namespace Ecierge.Uno.Controls;

/// <summary>
/// The reveal button of <see cref="SensitivePasswordBox"/>, in the template of its inner password box. It shows the arrow cursor, as the reveal button of <see cref="PasswordBox"/> does.
/// </summary>
/// <remarks>
/// On Windows a password box shows the text cursor over all of its template, and gives the arrow cursor only to the template part named <c>RevealButton</c>. This button cannot be that part: the password box would then handle the button itself and show the value while it is pressed.
/// </remarks>
public sealed partial class SensitivePasswordBoxRevealButton : Button
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SensitivePasswordBoxRevealButton"/> class.
    /// </summary>
    public SensitivePasswordBoxRevealButton()
    {
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Arrow);
    }
}
