namespace Ecierge.Uno.Controls;

using Microsoft.UI.Xaml.Data;

/// <summary>
/// Reads the value of a property path of an object as a text, the way a binding shows it.
/// </summary>
public class BindingEvaluator
{
    public object? Evaluate(object source, string path) => Read(source, path, TextBlock.TextProperty);

    /// <summary>
    /// Reads the value of a property path of an object as it is.
    /// </summary>
    public object? GetValue(object source, string path) => Read(source, path, FrameworkElement.TagProperty);

    private static object? Read(object source, string path, DependencyProperty property)
    {
        var tb = new TextBlock();

        var binding = new Binding
        {
            Path = new PropertyPath(path),
            Source = source,
            Mode = BindingMode.OneTime
        };

        tb.SetBinding(property, binding);

        var result = tb.GetValue(property);

        tb.ClearValue(property);

        return result;
    }
}
