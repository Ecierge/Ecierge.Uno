namespace Ecierge.Uno.Navigation;

using Microsoft.Xaml.Interactivity;

/// <summary>
/// Goes back in the history of the window, for example from the click of a button.
/// </summary>
/// <example>
/// <code language="xml">
/// &lt;Button Content="Back" IsEnabled="{Binding (nav:Navigation.CanGoBack), ElementName=Root}"&gt;
///     &lt;interactivity:Interaction.Behaviors&gt;
///         &lt;core:EventTriggerBehavior EventName="Click"&gt;
///             &lt;nav:NavigateBackAction /&gt;
///         &lt;/core:EventTriggerBehavior&gt;
///     &lt;/interactivity:Interaction.Behaviors&gt;
/// &lt;/Button&gt;
/// </code>
/// </example>
public partial class NavigateBackAction : DependencyObject, IAction
{
    /// <inheritdoc />
    /// <exception cref="RootNavigationRegionMissingException">The sender is in no navigation region.</exception>
    public object? Execute(object sender, object parameter)
    {
        if (sender is not FrameworkElement element) return null;
        var navigator = element.FindNavigationRegion().Navigator;
        return NavigationActionLog.Run(nameof(NavigateBackAction), navigator, "the page before", () => navigator.GoBackAsync(sender)).AsTask();
    }
}

/// <summary>
/// Goes forward in the history of the window, for example from the click of a button.
/// </summary>
public partial class NavigateForwardAction : DependencyObject, IAction
{
    /// <inheritdoc />
    /// <exception cref="RootNavigationRegionMissingException">The sender is in no navigation region.</exception>
    public object? Execute(object sender, object parameter)
    {
        if (sender is not FrameworkElement element) return null;
        var navigator = element.FindNavigationRegion().Navigator;
        return NavigationActionLog.Run(nameof(NavigateForwardAction), navigator, "the next page", () => navigator.GoForwardAsync(sender)).AsTask();
    }
}
