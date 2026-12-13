namespace Ecierge.Uno.Navigation.Navigators;

using System;
using System.Threading.Tasks;

public abstract class ContentControlNavigatorBase<TContentControl>(IServiceProvider serviceProvider) : FactoryNavigator<TContentControl>(serviceProvider)
    where TContentControl : ContentControl
{
    /// <inheritdoc/>
    protected override FrameworkElement? WaitForVisualTreeTarget => Target.Content as FrameworkElement;

    /// <inheritdoc/>
    protected override bool TryClearContent()
    {
        ReplaceView(null);
        return true;
    }

    /// <summary>
    /// Shows a view in place of the one that the control shows, and releases that one if it was never loaded, as when
    /// another page is navigated to before the layout has shown it.
    /// </summary>
    /// <param name="view">The view to show, or <see langword="null"/> to show none.</param>
    private protected void ReplaceView(FrameworkElement? view)
    {
        var replaced = Target.Content as FrameworkElement;
        Target.Content = view;
        ReleaseNeverLoadedView(replaced);
    }
}

public class ContentControlNavigator : ContentControlNavigatorBase<ContentControl>
{
    public ContentControlNavigator(IServiceProvider serviceProvider) : base(serviceProvider) { }

#pragma warning disable CS1998 // Async method lacks 'await' operators and will run synchronously
    protected override async ValueTask<NavigationResult> NavigateCoreAsync(NavigationRequest request)
    {
        // TODO: Check if view is the same as the current view
        var result = CreateView(request);
        if (!result.Success) return result;

        var view = (FrameworkElement)result.Result!;
        ReplaceView(view);
        // The navigator keeps the view it shows, as the other navigators that create views do
        return new NavigationResult(result.Request!, view);
    }
#pragma warning restore CS1998 // Async method lacks 'await' operators and will run synchronously
}
