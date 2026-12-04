namespace Ecierge.Uno.Controls;

/// <summary>
/// The access of the user to the sensitive data of a page, which a <see cref="SensitivePasswordBox"/> shows only while it is <see cref="Unlocked"/>.
/// </summary>
public enum SensitiveDataAccess
{
    /// <summary>
    /// The data is locked: the value stays hidden, and the reveal button asks to unlock the data.
    /// </summary>
    Locked,

    /// <summary>
    /// The data is being unlocked, for example while Windows Hello, Face ID or a fingerprint reader verifies the user: the reveal button is disabled.
    /// </summary>
    Unlocking,

    /// <summary>
    /// The data is unlocked: the reveal button shows or hides the value.
    /// </summary>
    Unlocked,
}
