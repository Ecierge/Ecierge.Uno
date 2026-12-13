#if __WASM__
namespace Ecierge.Uno.App.RuntimeTests;

using System.Collections.Generic;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Windows.System;

using global::Uno.Foundation;

/// <summary>
/// The keyboard of the runtime tests in a browser: it raises the events of a key on the element of the page that has the focus, where Uno gets the events of the real keyboard.
/// </summary>
/// <remarks>
/// A browser does nothing by itself for the events of a script, so this also does what the browser does in a text box when nobody prevents it: it types the character and moves the caret. For Tab nothing is missing, because Uno moves the focus itself.
/// </remarks>
internal static class BrowserKeyboard
{
    // A key can move the focus, so every event looks for the focused element again
    private const string PressFunction =
        """
        (function (key, text, modifiers) {
            const flagOf = { Control: "ctrlKey", Meta: "metaKey", Shift: "shiftKey" };
            const held = {};
            const raise = (type, key) => (document.activeElement ?? document.body).dispatchEvent(new KeyboardEvent(type, { key, bubbles: true, cancelable: true, ...held }));

            for (const modifier of modifiers) {
                held[flagOf[modifier]] = true;
                raise("keydown", modifier);
            }

            const isPrevented = !raise("keydown", key);
            const field = document.activeElement;
            if (!isPrevented && !held.ctrlKey && !held.metaKey && (field instanceof HTMLTextAreaElement || field instanceof HTMLInputElement)) {
                const moveCaret = position => field.setSelectionRange(position, position);
                if (text) document.execCommand("insertText", false, text);
                else if (held.shiftKey) { }
                else if (key === "Home") moveCaret(0);
                else if (key === "End") moveCaret(field.value.length);
                else if (key === "ArrowLeft") moveCaret(Math.max(field.selectionStart - 1, 0));
                else if (key === "ArrowRight") moveCaret(Math.min(field.selectionEnd + 1, field.value.length));
            }

            raise("keyup", key);
            for (const modifier of modifiers) {
                held[flagOf[modifier]] = false;
                raise("keyup", modifier);
            }
        })
        """;

    /// <summary>
    /// Presses and releases a key.
    /// </summary>
    /// <param name="key">The key to press, or <see cref="VirtualKey.None"/> for the key that types <paramref name="character"/>.</param>
    /// <param name="modifiers">The modifier keys that are held down.</param>
    /// <param name="character">The character that the key types, if it types one.</param>
    public static void Press(VirtualKey key, VirtualKeyModifiers modifiers, char? character)
    {
        if (modifiers.HasFlag(VirtualKeyModifiers.Menu)) throw new AssertInconclusiveException("Uno does not recognize the Alt key on the browser head.");

        var text = key is VirtualKey.Space ? " " : character?.ToString() ?? "";
        var name = text.Length > 0 ? text : NameOf(key);
        WebAssemblyRuntime.InvokeJS($"""{PressFunction}("{WebAssemblyRuntime.EscapeJs(name)}", "{WebAssemblyRuntime.EscapeJs(text)}", [{string.Join(", ", NamesOf(modifiers))}])""");
    }

    /// <summary>
    /// The name that a browser gives to the key in <c>KeyboardEvent.key</c>.
    /// </summary>
    private static string NameOf(VirtualKey key) => key switch
    {
        VirtualKey.Up or VirtualKey.Down or VirtualKey.Left or VirtualKey.Right => $"Arrow{key}",
        VirtualKey.Enter or VirtualKey.Escape or VirtualKey.Tab or VirtualKey.Home or VirtualKey.End or VirtualKey.F4 => key.ToString(),
        _ => throw new AssertInconclusiveException($"The browser keyboard of the tests does not know the key {key} yet."),
    };

    private static IEnumerable<string> NamesOf(VirtualKeyModifiers modifiers)
    {
        if (modifiers.HasFlag(VirtualKeyModifiers.Control)) yield return "\"Control\"";
        if (modifiers.HasFlag(VirtualKeyModifiers.Shift)) yield return "\"Shift\"";
        if (modifiers.HasFlag(VirtualKeyModifiers.Windows)) yield return "\"Meta\"";
    }
}
#endif
