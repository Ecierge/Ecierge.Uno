namespace Ecierge.Uno.App.RuntimeTests;

using System;
using System.Reflection;
using System.Threading.Tasks;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;

using global::Uno.UI.RuntimeTests;

/// <summary>
/// The pointer and the keyboard of the runtime tests. A head that cannot emulate one of them reports the test inconclusive.
/// </summary>
internal static class TestInput
{
    /// <summary>
    /// Returns the injector of pointer input.
    /// </summary>
    public static InputInjectorHelper RequirePointer()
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

    /// <summary>
    /// The middle of the element in the coordinates of the window.
    /// </summary>
    public static Point CenterOf(FrameworkElement element) =>
        element.TransformToVisual(null).TransformPoint(new Point(element.ActualWidth / 2, element.ActualHeight / 2));

    /// <summary>
    /// Presses and releases a key the way the keyboard does: the key goes to the focused element, through the preview and the bubbling events, and moves the focus when it is a Tab that nobody handled.
    /// </summary>
    /// <param name="root">The root that has the focus.</param>
    /// <param name="key">The key to press.</param>
    /// <param name="modifiers">The modifier keys that are held down.</param>
    /// <param name="character">The character that the key types, if it types one.</param>
    /// <remarks>
    /// <see cref="Windows.UI.Input.Preview.Injection.InputInjector"/> of Uno 6.7 does not implement the injection of keyboard input, so this enters the pipeline where the window of the Skia heads does: at the keyboard manager of the content root, which is internal.
    /// Replace it with <c>InjectKeyboardInput</c> when Uno implements that method.
    /// The browser head has no such manager: its keys come from the page, see <c>BrowserKeyboard</c>.
    /// </remarks>
    public static async Task PressAsync(XamlRoot root, VirtualKey key, VirtualKeyModifiers modifiers = VirtualKeyModifiers.None, char? character = null)
    {
#if __WASM__
        BrowserKeyboard.Press(key, modifiers, character);
#else
        var keyboard = RequireKeyboard(root);

        keyboard.Send(key, modifiers, character, down: true);
        keyboard.Send(key, VirtualKeyModifiers.None, character: null, down: false);
#endif
        await UIHelper.WaitForIdle();
    }

    /// <summary>
    /// Holds a modifier key down while <paramref name="action"/> runs.
    /// </summary>
    public static async Task HoldAsync(XamlRoot root, VirtualKey key, VirtualKeyModifiers modifiers, Func<Task> action)
    {
#if __WASM__
        await Task.CompletedTask;
        throw new AssertInconclusiveException("The browser head cannot hold a key down.");
#else
        var keyboard = RequireKeyboard(root);

        keyboard.Send(key, modifiers, character: null, down: true);
        try
        {
            await action();
        }
        finally
        {
            keyboard.Send(key, VirtualKeyModifiers.None, character: null, down: false);
        }
#endif
    }

    /// <summary>
    /// Reports a click on an item to the list, with the modifier keys that the event of the pointer carries, the way the release of a pointer does.
    /// </summary>
    /// <remarks>
    /// The injected pointer of Uno carries no modifier keys, whatever keys are held down, so this calls the internal method that the release of a pointer ends in.
    /// </remarks>
    public static void Click(ListViewBase list, int index, VirtualKeyModifiers modifiers)
    {
        var click = typeof(ListViewBase).GetMethod("OnItemClicked", BindingFlags.Instance | BindingFlags.NonPublic, [typeof(int), typeof(VirtualKeyModifiers)]);
        if (click is null) throw new AssertInconclusiveException("This version of Uno has no entry point for a click that the tests know.");

        click.Invoke(list, BindingFlags.DoNotWrapExceptions, binder: null, [index, modifiers], culture: null);
    }

    /// <summary>
    /// Types the text into the focused element, one key press per character.
    /// </summary>
    public static async Task TypeAsync(XamlRoot root, string text)
    {
        foreach (var character in text) await PressAsync(root, VirtualKey.None, character: character);
    }

#if !__WASM__
#if WINDOWS
    // The injector of Windows types into whatever window of the desktop has the focus, and an unpackaged app is not allowed to use it
    private static Keyboard RequireKeyboard(XamlRoot root) => throw new AssertInconclusiveException("The Windows head cannot inject keyboard input.");
#else
    private static Keyboard RequireKeyboard(XamlRoot root)
    {
        var visualTree = ValueOf(root, "VisualTree");
        var contentRoot = ValueOf(visualTree, "ContentRoot");
        var inputManager = ValueOf(contentRoot, "InputManager");
        var manager = ValueOf(inputManager, "Keyboard");
        var send = manager.GetType().GetMethod("OnKeyTestingOnly", Members, [typeof(KeyEventArgs), typeof(bool)]);
        var createArgs = typeof(KeyEventArgs).GetConstructor(Members, [typeof(string), typeof(VirtualKey), typeof(VirtualKeyModifiers), typeof(CorePhysicalKeyStatus), typeof(char?)]);
        if (send is null || createArgs is null) throw new AssertInconclusiveException("This version of Uno has no entry point for keyboard input that the tests know.");

        return new Keyboard(manager, send, createArgs);
    }

    private static object ValueOf(object owner, string property) =>
        owner.GetType().GetProperty(property, Members)?.GetValue(owner)
        ?? throw new AssertInconclusiveException($"This head has no '{property}' on the way to its keyboard manager.");
#endif

    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private sealed record Keyboard(object Manager, MethodInfo SendMethod, ConstructorInfo CreateArgs)
    {
        public void Send(VirtualKey key, VirtualKeyModifiers modifiers, char? character, bool down)
        {
            var status = new CorePhysicalKeyStatus { RepeatCount = 1, IsKeyReleased = !down, IsMenuKeyDown = modifiers.HasFlag(VirtualKeyModifiers.Menu) };
            var args = CreateArgs.Invoke(["RuntimeTests", key, modifiers, status, character]);

            // Keeps the exception of a handler as it is, instead of the wrapper of the reflection
            SendMethod.Invoke(Manager, BindingFlags.DoNotWrapExceptions, binder: null, [args, down], culture: null);
        }
    }
#endif
}
