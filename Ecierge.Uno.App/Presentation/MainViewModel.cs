namespace Ecierge.Uno.App.Presentation;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;

using CommunityToolkit.Mvvm.Collections;

using Ecierge.Uno.Controls;
using Ecierge.Uno.Navigation;
using Microsoft.UI.Xaml.Data;

public partial class MainViewModel : ObservableObject
{
    private Navigator navigator;

#pragma warning disable MVVMTK0045 // Using [ObservableProperty] on fields is not AOT compatible for WinRT
    [ObservableProperty]
    private string? name;

    [ObservableProperty]
    private List<(string, string)> itemsSource;

    [ObservableProperty]
    private CollectionViewSource gropedItemsSource;

    [ObservableProperty]
    private CollectionViewSource gropedItemsSource2;

    /// <summary>
    /// The selected one of <see cref="GroupedPrices"/>. It starts as a value that is equal to an item, but is not taken from the items.
    /// </summary>
    [ObservableProperty]
    private Money? selectedPrice = new(20, "EUR");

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

    public class Person
    {
        public Person(string name, int age)
        {
            Name = name;
            Age = age;
        }
        public string Name { get; }
        public int Age { get; }

        /// <summary>
        /// The text of an editable box, which shows no <c>ItemTemplate</c>.
        /// </summary>
        public override string ToString() => Name;
    }

    public MainViewModel(
        IStringLocalizer localizer,
        IOptions<AppConfig> appInfo,
        Navigator navigator)
    {
        this.navigator = navigator;
        Title = "Main";
        Title += $" - {localizer["ApplicationName"]}";
        Title += $" - {appInfo?.Value?.Environment}";
        GoToSecond = new AsyncRelayCommand(GoToSecondView);
        GoToPageContentControl = new AsyncRelayCommand(GoToPageContentControlView);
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

        itemsSource = groups;

        gropedItemsSource = new CollectionViewSource()
        {
            IsSourceGrouped = true,
            Source = groups.GroupBy(x => x.Item1)
                           .ToList()
        };
        gropedItemsSource2 = new CollectionViewSource()
        {
            IsSourceGrouped = true,
            Source = new List<Person>()
            {
                new Person("Alice", 30),
                new Person("Bob", 25),
                new Person("Charlie", 35),
                new Person("David", 28),
                new Person("Eve", 22),
                new Person("Frank", 40),
                new Person("Grace", 27),
                new Person("Heidi", 32),
                new Person("Ivan", 29),
                new Person("Judy", 24)
            }.GroupBy(p => p.Age < 30 ? "Under 30" : "30 and Over")
             .ToList()
        };
        GroupedPrices = new CollectionViewSource()
        {
            IsSourceGrouped = true,
            // On Windows an equal value selects its item only when the groups are observable
            Source = new ObservableGroupedCollection<string, Money>(new List<Money>()
            {
                new(10, "EUR"),
                new(20, "EUR"),
                new(50, "EUR"),
                new(10, "USD"),
                new(20, "USD"),
                new(50, "USD"),
                new(10, "GBP"),
                new(20, "GBP")
            }.GroupBy(price => price.Currency))
        };
    }
    public string? Title { get; }

    /// <summary>
    /// Prices by currency, for a box whose items are value objects.
    /// </summary>
    public CollectionViewSource GroupedPrices { get; }

    public ICommand GoToSecond { get; }
    public ICommand GoToPageContentControl { get; }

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
        if (string.IsNullOrWhiteSpace(Name)) return;
        await navigator.NavigateLocalSegmentAsync(this, "Second", new Entity(Name));
    }
    private async Task GoToPageContentControlView()
    {
        if (string.IsNullOrWhiteSpace(Name)) return;
        await navigator.NavigateLocalSegmentAsync(this, "PageContentControl", new Entity(Name));
    }

}
