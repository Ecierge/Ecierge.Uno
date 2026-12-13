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
        var view = Target.Content as FrameworkElement;
        Target.Content = null;
        ReleaseNeverLoadedView(view);
        return true;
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
        var contentControl = Target;
        contentControl.Content = view;
        // The navigator keeps the view it shows, as the other navigators that create views do
        return new NavigationResult(result.Request!, view);
    }
#pragma warning restore CS1998 // Async method lacks 'await' operators and will run synchronously
}
