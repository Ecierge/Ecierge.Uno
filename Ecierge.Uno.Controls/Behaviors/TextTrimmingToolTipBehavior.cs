namespace Ecierge.Uno.Behaviors;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Xaml.Interactivity;

/// <summary>
/// Shows the full text of a one-line <see cref="TextBlock"/> as a tooltip only while the text does not fit.
/// </summary>
/// <remarks>
/// On Uno <see cref="TextBlock.IsTextTrimmed"/> stays <see langword="false"/> for a line cut off with an ellipsis and
/// <see cref="TextBlock.IsTextTrimmedChanged"/> is never raised, so there the behavior measures the whole text itself.
/// The <c>HAS_UNO</c> code can go once Uno fixes <see href="https://github.com/unoplatform/uno/issues/26137">issue 26137</see>.
/// </remarks>
public class TextTrimmingToolTipBehavior : Behavior<TextBlock>
{
    private long textCallbackToken;

    /// <inheritdoc/>
    protected override void OnAttached()
    {
        base.OnAttached();

#if HAS_UNO
        AssociatedObject.SizeChanged += OnSizeChanged;
#else
        AssociatedObject.IsTextTrimmedChanged += OnIsTextTrimmedChanged;
#endif
        textCallbackToken = AssociatedObject.RegisterPropertyChangedCallback(TextBlock.TextProperty, OnTextChanged);

        UpdateToolTip(AssociatedObject);
    }

    /// <inheritdoc/>
    protected override void OnDetaching()
    {
#if HAS_UNO
        AssociatedObject.SizeChanged -= OnSizeChanged;
#else
        AssociatedObject.IsTextTrimmedChanged -= OnIsTextTrimmedChanged;
#endif
        AssociatedObject.UnregisterPropertyChangedCallback(TextBlock.TextProperty, textCallbackToken);
        ToolTipService.SetToolTip(AssociatedObject, null);

        base.OnDetaching();
    }

    // A new text of an already trimmed line may change neither its size nor IsTextTrimmed.
    private void OnTextChanged(DependencyObject sender, DependencyProperty property) => UpdateToolTip((TextBlock)sender);

    private static void UpdateToolTip(TextBlock textBlock) =>
        ToolTipService.SetToolTip(textBlock, IsTrimmed(textBlock) ? textBlock.Text : null);

#if HAS_UNO
    private void OnSizeChanged(object sender, SizeChangedEventArgs args) => UpdateToolTip((TextBlock)sender);

    private static bool IsTrimmed(TextBlock textBlock)
    {
        var wholeText = new TextBlock
        {
            Text = textBlock.Text,
            FontFamily = textBlock.FontFamily,
            FontSize = textBlock.FontSize,
            FontStretch = textBlock.FontStretch,
            FontStyle = textBlock.FontStyle,
            FontWeight = textBlock.FontWeight,
            CharacterSpacing = textBlock.CharacterSpacing,
            Padding = textBlock.Padding,
            // Rounded up, the width would exceed the width of a line that fits.
            UseLayoutRounding = false
        };
        wholeText.Measure(new(double.PositiveInfinity, double.PositiveInfinity));

        return wholeText.DesiredSize.Width > textBlock.ActualWidth;
    }
#else
    private void OnIsTextTrimmedChanged(TextBlock sender, IsTextTrimmedChangedEventArgs args) => UpdateToolTip(sender);

    private static bool IsTrimmed(TextBlock textBlock) => textBlock.IsTextTrimmed;
#endif
}
