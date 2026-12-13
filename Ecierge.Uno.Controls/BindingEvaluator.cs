namespace Ecierge.Uno.Controls;

using Microsoft.UI.Xaml.Data;

/// <summary>
/// Reads the value of a property path of an object as a text, the way a binding shows it.
/// </summary>
public class BindingEvaluator
{
    public object? Evaluate(object source, string path)
    {
        var tb = new TextBlock();

        var binding = new Binding
        {
            Path = new PropertyPath(path),
            Source = source,
            Mode = BindingMode.OneTime
        };

        tb.SetBinding(TextBlock.TextProperty, binding);

        var result = tb.Text;

        tb.ClearValue(TextBlock.TextProperty);

        return result;
    }
}
