namespace Ecierge.Uno.App.Presentation;

using System;
using System.Threading.Tasks;
using System.Windows.Input;

using Ecierge.Uno.Navigation;

/// <summary>
/// Shows the entity of the route and loads it again when the user clicks the last breadcrumb.
/// </summary>
public sealed partial class SecondViewModel : ObservableObject, IRefreshable, IDisposable
{
    private readonly NavigationEntity<Entity> entity;

#pragma warning disable MVVMTK0045 // Using [ObservableProperty] on fields is not AOT compatible for WinRT
    [ObservableProperty]
    private string? name;

    [ObservableProperty]
    private string? loadedAt;
#pragma warning restore MVVMTK0045 // Using [ObservableProperty] on fields is not AOT compatible for WinRT

    public string Title { get; } = "Second";

    /// <summary>
    /// Gets the command that loads the entity again; the last breadcrumb runs it.
    /// </summary>
    public ICommand RefreshCommand { get; }

    /// <summary>
    /// Creates the view model of the page of an entity.
    /// </summary>
    /// <param name="name">The handle of the entity of the data segment <c>name</c>.</param>
    public SecondViewModel(NavigationEntity<Entity> name)
    {
        entity = name;
        // The page shows a load that fails, so the command does not throw the failure again on the thread of the user
        // interface, where nobody would handle it
        RefreshCommand = new AsyncRelayCommand(() => entity.ReloadAsync(), AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        // A reload, by this page or by anybody else, replaces the load that the page shows
        entity.Changed += OnEntityChanged;
        _ = ShowAsync();
    }

    /// <summary>
    /// Stops following the entity when the page is left. The history keeps the handle, which would otherwise keep the
    /// view model and make it show every reload.
    /// </summary>
    public void Dispose() => entity.Changed -= OnEntityChanged;

    private void OnEntityChanged(object? sender, EventArgs e) => _ = ShowAsync();

    private async Task ShowAsync()
    {
        LoadedAt = "Loading…";
        var load = entity.GetAsync();
        try
        {
            var loaded = await load;
            // A reload that started meanwhile shows its own result, also when the load that it replaced ends later
            if (load != entity.LoadTask) return;

            Name = loaded.Name;
            LoadedAt = $"Loaded at {DateTime.Now:T}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (load == entity.LoadTask) LoadedAt = $"Could not load: {ex.Message}";
        }
    }
}
