namespace Ecierge.Uno.App.Presentation;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;

using Ecierge.Uno.Controls;
using Ecierge.Uno.Navigation;
using Microsoft.UI.Xaml.Data;

public partial class MainViewModel : ObservableObject
{
    private Navigator navigator;

#pragma warning disable MVVMTK0045 // Using [ObservableProperty] on fields is not AOT compatible for WinRT
    // The buttons that open the second page and the page content control need a name: it is the id of the entity in the route
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GoToSecond))]
    [NotifyCanExecuteChangedFor(nameof(GoToPageContentControl))]
    [NotifyPropertyChangedFor(nameof(HasName))]
    private string? name;

    [ObservableProperty]
    private CollectionViewSource? gropedItemsSource;

    [ObservableProperty]
    private SensitiveDataAccess dataAccess;

    [ObservableProperty]
    private bool canViewSensitiveData = true;

    [ObservableProperty]
    private bool isRevealAllSensitiveData;

    [ObservableProperty]
    private bool isVerificationSuccessful = true;

    [ObservableProperty]
    private string? accountPassword = "Correct horse battery staple";

    [ObservableProperty]
    private string? accountPin = "2468";
#pragma warning restore MVVMTK0045 // Using [ObservableProperty] on fields is not AOT compatible for WinRT

    public MainViewModel(
        IStringLocalizer localizer,
        IOptions<AppConfig> appInfo,
        Navigator navigator)
    {
        this.navigator = navigator;
        Title = "Main";
        Title += $" - {localizer["ApplicationName"]}";
        Title += $" - {appInfo?.Value?.Environment}";
        GoToSecond = new AsyncRelayCommand(GoToSecondView, () => HasName);
        GoToPageContentControl = new AsyncRelayCommand(GoToPageContentControlView, () => HasName);
        UnlockSensitiveData = new AsyncRelayCommand(UnlockSensitiveDataAsync);
        LockSensitiveData = new RelayCommand(LockSensitiveDataNow);

        var groups = new List<(string, string)>();
        for(int i = 0; i < 5; i++)
        {
            for (int j = 0; j < 5; j++)
            {
                groups.Add(($"Group {i}", $"Item {j}"));
            }
        }

        gropedItemsSource = new CollectionViewSource()
        {
            IsSourceGrouped = true,
            Source = groups.GroupBy(x => x.Item1)
                           .ToList()
        };
    }
    public string? Title { get; }

    public bool HasName => !string.IsNullOrWhiteSpace(Name);

    public IAsyncRelayCommand GoToSecond { get; }

    public IAsyncRelayCommand GoToPageContentControl { get; }

    /// <summary>
    /// Unlocks the sensitive data of the demo; a delay of a second stands for the verification of the user, for example by Windows Hello.
    /// </summary>
    public IAsyncRelayCommand UnlockSensitiveData { get; }

    /// <summary>
    /// Locks the sensitive data of the demo again.
    /// </summary>
    public ICommand LockSensitiveData { get; }

    private async Task UnlockSensitiveDataAsync()
    {
        DataAccess = SensitiveDataAccess.Unlocking;
        await Task.Delay(TimeSpan.FromSeconds(1));

        // "Lock" clicked during the verification wins over its result.
        if (DataAccess == SensitiveDataAccess.Unlocking && IsVerificationSuccessful)
        {
            DataAccess = SensitiveDataAccess.Unlocked;
        }
        else
        {
            LockSensitiveDataNow();
        }
    }

    private void LockSensitiveDataNow()
    {
        DataAccess = SensitiveDataAccess.Locked;
        IsRevealAllSensitiveData = false;
    }

    // "Show all" unlocks the data first while it is locked.
    partial void OnIsRevealAllSensitiveDataChanged(bool value)
    {
        if (value && DataAccess == SensitiveDataAccess.Locked && UnlockSensitiveData.CanExecute(null))
        {
            UnlockSensitiveData.Execute(null);
        }
    }

    private async Task GoToSecondView()
    {
        await navigator.NavigateLocalSegmentAsync(this, "Second", Entity.FromName(Name!));
    }
    private async Task GoToPageContentControlView()
    {
        await navigator.NavigateLocalSegmentAsync(this, "PageContentControl", Entity.FromName(Name!));
    }

}
