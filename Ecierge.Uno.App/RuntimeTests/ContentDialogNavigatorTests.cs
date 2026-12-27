namespace Ecierge.Uno.App.RuntimeTests;

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Navigators;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Windows.System;

using global::Uno.UI.RuntimeTests;

using NavigationProperties = global::Ecierge.Uno.Navigation.Navigation;
using Region = global::Ecierge.Uno.Navigation.Regions.NavigationRegion;

/// <summary>
/// A content dialog that a navigation closes. It can refuse to close, as a handler of its
/// <see cref="ContentDialog.Closing"/> event does to keep changes that are not saved.
/// </summary>
[TestClass]
[RunsOnUIThread]
public sealed class ContentDialogNavigatorTests
{
    [TestMethod]
    public Task Going_back_over_a_dialog_that_refuses_to_close_must_keep_the_dialog_and_its_entry()
     => CheckRefusalAsync(isDeferred: false);

    [TestMethod]
    public Task Going_back_over_a_dialog_that_refuses_to_close_after_a_deferral_must_keep_the_dialog_and_its_entry()
     => CheckRefusalAsync(isDeferred: true);

    [TestMethod]
    public async Task Going_back_over_a_dialog_that_cancels_only_while_it_decides_must_wait_for_its_decision()
    {
#if WINDOWS
        var (navigator, services) = await CreateRootAsync();
        using var _ = services;
        var dialog = await OpenDialogAsync(navigator);
        dialog.Refuses = false;
        dialog.IsDeferred = true;
        dialog.CancelsWhileItDecides = true;

        try
        {
            var response = await navigator.GoBackAsync(this).AsTask().WaitAsync(TimeSpan.FromSeconds(10));

            Assert.IsTrue(response.Success, "Expected the decision of the dialog, which is to close.");
            Assert.AreEqual("Page", navigator.ActualRoute.ToPath(), "Expected the page below the dialog.");
            Assert.AreEqual("Page", navigator.Journal.Current?.Path, "Expected the entry of the page.");
        }
        finally
        {
            await CloseAsync(dialog);
        }
#else
        await Task.CompletedTask;
        throw new AssertInconclusiveException("Only the Windows App SDK tells that a closing that was deferred is decided.");
#endif
    }

    [TestMethod]
    public async Task Going_back_from_another_thread_must_close_the_dialog_on_the_thread_of_the_user_interface()
    {
        var (navigator, services) = await CreateRootAsync();
        using var _ = services;
        var dialog = await OpenDialogAsync(navigator);
        dialog.Refuses = false;
        dialog.IsDeferred = true;
        bool? isDetachedOnItsThread = null;
        navigator.LeafNavigator.Parent!.ChildNavigatorChanged += (_, _) => isDetachedOnItsThread = dialog.DispatcherQueue.HasThreadAccess;

        try
        {
            var response = await Task.Run(() => navigator.GoBackAsync(this).AsTask()).WaitAsync(TimeSpan.FromSeconds(10));

            Assert.IsTrue(response.Success, "Expected the dialog to close.");
            Assert.IsTrue(dialog.IsClosingOnItsThread, "Expected the dialog to be hidden on the thread of the user interface.");
            Assert.IsTrue(isDetachedOnItsThread, "Expected the dialog to be detached on the thread of the user interface.");
        }
        finally
        {
            await CloseAsync(dialog);
        }
    }

    [TestMethod]
    public async Task A_dialog_that_is_closed_after_the_services_of_its_region_are_disposed_must_not_end_the_application()
    {
        var (navigator, services) = await CreateRootAsync();
        var dialog = await OpenDialogAsync(navigator);
        var errors = new List<Exception>();
        void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            errors.Add(e.Exception);
            e.Handled = true;
        }

        // As when a window is closed while the dialog is open
        await services.DisposeAsync();
        Application.Current.UnhandledException += OnUnhandledException;
        try
        {
            await CloseAsync(dialog);
        }
        finally
        {
            Application.Current.UnhandledException -= OnUnhandledException;
        }

        Assert.IsEmpty(errors, $"Errors: {string.Join(" | ", errors)}");
    }

    [TestMethod]
    public async Task Enter_in_a_dialog_around_a_view_must_press_the_button_that_the_options_make_the_default_one()
    {
        var (navigator, services) = await CreateRootAsync(options => options with { DialogDefaultButton = ContentDialogButton.Close });
        using var _ = services;
        await navigator.NavigateRouteAsync(this, "Page/!Plain");
        var dialog = navigator.LeafNavigator.Target as ContentDialog;
        Assert.IsNotNull(dialog, "Expected a dialog around the view.");
        var closed = new TaskCompletionSource();
        dialog.Closed += (_, _) => closed.TrySetResult();

        try
        {
            var box = (TextBox)dialog.Content;
            box.Focus(FocusState.Keyboard);
            await UIHelper.WaitForIdle();

            await TestInput.PressAsync(box.XamlRoot!, VirtualKey.Enter);
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await UIHelper.WaitForIdle();

            Assert.AreEqual("Page", navigator.ActualRoute.ToPath(), "Expected Enter to close the dialog as its close button does.");
        }
        finally
        {
            dialog.Hide();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await UIHelper.WaitForIdle();
        }
    }

    private async Task<GuardedDialog> OpenDialogAsync(Navigator navigator)
    {
        var opened = await navigator.NavigateRouteAsync(this, "Page/!Guarded");
        var dialog = navigator.LeafNavigator.Target as GuardedDialog;
        Assert.IsTrue(opened.Success, "Expected the dialog to open.");
        Assert.IsNotNull(dialog, "Expected the navigator of the dialog.");
        return dialog;
    }

    /// <summary>
    /// Closes the dialog and waits for that, also when it is still deciding: it must not close after the services of the
    /// test are disposed.
    /// </summary>
    private static async Task CloseAsync(GuardedDialog dialog)
    {
        dialog.Refuses = false;
        dialog.Hide();
        await dialog.WhenClosed.WaitAsync(TimeSpan.FromSeconds(5));
        await UIHelper.WaitForIdle();
    }

    private async Task CheckRefusalAsync(bool isDeferred)
    {
        var (navigator, services) = await CreateRootAsync();
        using var _ = services;
        var dialog = await OpenDialogAsync(navigator);
        dialog.IsDeferred = isDeferred;

        try
        {
            var refused = await navigator.GoBackAsync(this).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
            var routeAfterRefusal = navigator.ActualRoute.ToPath();
            var entryAfterRefusal = navigator.Journal.Current?.Path;
            var isShownAfterRefusal = dialog.IsLoaded;
            dialog.Refuses = false;
            var closed = await navigator.GoBackAsync(this).AsTask().WaitAsync(TimeSpan.FromSeconds(10));

            Assert.IsFalse(refused.Success, "Expected no success while the dialog stays.");
            Assert.AreEqual("Page/!Guarded", routeAfterRefusal, "Expected the dialog to stay in the route.");
            Assert.AreEqual("Page/!Guarded", entryAfterRefusal, "Expected the entry of the dialog to stay the current one.");
            Assert.IsTrue(isShownAfterRefusal, "Expected the dialog to stay on the screen.");
            Assert.IsTrue(closed.Success, "Expected the dialog that agrees to close.");
            Assert.AreEqual("Page", navigator.ActualRoute.ToPath(), "Expected the page below the dialog.");
            Assert.AreEqual("Page", navigator.Journal.Current?.Path, "Expected the entry of the page.");
        }
        finally
        {
            await CloseAsync(dialog);
        }
    }

    /// <summary>
    /// Creates a root region with a page, the dialog Guarded and the dialog Plain around a view, with services of its own.
    /// </summary>
    private static async Task<(Navigator Navigator, ServiceProvider Services)> CreateRootAsync(
        Func<NavigationOptions, NavigationOptions>? configure = null
    )
    {
        var root = new ContentControl();
        await UIHelper.Load(root);
        var window = ((App)Application.Current).MainWindow ?? throw new InvalidOperationException("The app has no window.");

        var collection = new ServiceCollection();
        collection.AddLogging();
        // Without a rule that allows them, all routes are refused
        collection.AddSingleton<IAuthorizationService, DemoAuthorizationService>();
        collection.AddNavigation(configure, routeBuilder: (views, _, routes) =>
        {
            views.Register(new ViewMap<Page>(), new ViewMap<GuardedDialog>(), new ViewMap<TextBox>());
            routes.Register((v, _) => [
                new NameSegment("Page", v[typeof(Page)], isDefault: true),
                new DialogSegment("Guarded", v[typeof(GuardedDialog)]),
                new DialogSegment("Plain", v[typeof(TextBox)])
            ]);
        });
        // A content dialog is shown in a XamlRoot, which the navigator does not give it on every platform
        collection.AddTransient(_ => new GuardedDialog { XamlRoot = root.XamlRoot });
        var services = collection.BuildServiceProvider();

        root.AttachRootNavigationRegion(
            new NavigationScope(services.CreateScope(), window, services.GetRequiredService<IRouteRegistry>().RootSegment, root)
        );
        var region = root.GetValue(NavigationProperties.InfoProperty) as Region
            ?? throw new InvalidOperationException("The root region is not attached.");
        return (region.Navigator, services);
    }

    /// <summary>
    /// A dialog that refuses to close until it is told to agree.
    /// </summary>
    private sealed class GuardedDialog : ContentDialog
    {
        private readonly TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public GuardedDialog()
        {
            CloseButtonText = "Close";
            Content = new TextBlock { Text = "Changes that are not saved" };
            Closing += OnClosing;
            Closed += (_, _) => closed.TrySetResult();
        }

        /// <summary>
        /// Gets a task that completes when the dialog is closed.
        /// </summary>
        public Task WhenClosed => closed.Task;

        /// <summary>
        /// Gets or sets a value that makes the dialog refuse to close.
        /// </summary>
        public bool Refuses { get; set; } = true;

        /// <summary>
        /// Gets or sets a value that makes the dialog decide later, as after a question to the user.
        /// </summary>
        public bool IsDeferred { get; set; }

        /// <summary>
        /// Gets or sets a value that makes the dialog cancel the closing while it decides, as one does that stays open
        /// until its changes are saved.
        /// </summary>
        public bool CancelsWhileItDecides { get; set; }

        /// <summary>
        /// Gets a value that tells whether the last closing was started on the thread of the dialog.
        /// </summary>
        public bool? IsClosingOnItsThread { get; private set; }

        private async void OnClosing(ContentDialog sender, ContentDialogClosingEventArgs args)
        {
            IsClosingOnItsThread = DispatcherQueue.HasThreadAccess;
            if (!IsDeferred)
            {
                args.Cancel = Refuses;
                return;
            }

            var deferral = args.GetDeferral();
            args.Cancel = CancelsWhileItDecides;
            await Task.Delay(300);
            args.Cancel = Refuses;
            deferral.Complete();
        }
    }
}
