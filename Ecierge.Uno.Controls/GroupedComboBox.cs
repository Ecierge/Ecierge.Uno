namespace Ecierge.Uno.Controls;

using System;
using System.ComponentModel;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
#if HAS_UNO
using Microsoft.UI.Xaml.Data;
#endif
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
#if HAS_UNO
using Windows.Foundation.Collections;
#endif
using Windows.System;
using Windows.UI.Core;

/// <summary>
/// A combo box whose drop-down shows grouped items in several columns.
/// </summary>
/// <remarks>
/// <para>
/// The open drop-down has the focus on an item. The Up and Down keys move the focus through a column and the Left and Right keys to the nearest item of the neighbor column, whatever group it belongs to. The selection changes only when the focused item is accepted with Enter or Tab, or with Space when the box is not editable, or an item is clicked.
/// </para>
/// <para>
/// A text that is typed into a box that is not editable opens the drop-down and moves the focus to the item with that text, or else to the next item that starts with it. The selection does not change on the way, because the app can react to every selection, for example by moving the focus to another control. A pause ends the text.
/// </para>
/// <para>
/// The text of an item is followed when the item, or a step of <see cref="TextMemberPath"/> or <see cref="ItemsControl.DisplayMemberPath"/>, reports its change through <see cref="INotifyPropertyChanged"/>. The text of a <see cref="TextBlock"/> and the content of a <see cref="GroupedComboBoxItem"/> are followed too, other dependency properties are not. A change that is not reported can be missed by the search for a typed text until the box gets the focus again, and the closed box shows the former text until the item is selected again.
/// </para>
/// <para>
/// A value object selects the item that is equal to it. On Windows it does so only as <see cref="Selector.SelectedItem"/>, and in a grouped source only when the groups are observable, for example an <see cref="System.Collections.ObjectModel.ObservableCollection{T}"/>; otherwise WinUI finds only the very object that the source holds.
/// </para>
/// </remarks>
[TemplatePart(Name = EditableText, Type = typeof(TextBox))]
[TemplatePart(Name = Popup, Type = typeof(Popup))]
[TemplatePart(Name = DropDownButton, Type = typeof(Button))]
[TemplatePart(Name = ContentPresenter, Type = typeof(ContentPresenter))]
[TemplateVisualState(GroupName = PlaceholderStates, Name = PlaceholderVisible)]
[TemplateVisualState(GroupName = PlaceholderStates, Name = PlaceholderCollapsed)]
public partial class GroupedComboBox : ListViewBase
{
    #region TemplatePartNames

    private const string EditableText = "EditableText";
    private const string Popup = "Popup";
    private const string DropDownButton = "DropDownButton";
    private const string ContentPresenter = "ContentPresenter";

    #endregion TemplatePartNames

    #region VisualStateNames

    private const string PlaceholderStates = "PlaceholderStates";
    private const string PlaceholderVisible = "PlaceholderVisible";
    private const string PlaceholderCollapsed = "PlaceholderCollapsed";

    #endregion VisualStateNames

    /// <summary>
    /// The group style of a box that has none, one for every box, so that a change of it in one box stays there. It comes from the dictionary of the library, so that the app does not have to merge that dictionary.
    /// </summary>
    private static GroupStyle CreateDefaultGroupStyle()
    {
        var resources = new ResourceDictionary { Source = new Uri("ms-appx:///Ecierge.Uno.Controls/DefaultGroupedComboBoxGroupStyle.xaml") };
        var shared = (GroupStyle)resources["DefaultGroupedComboBoxGroupStyle"];

        // Uno can hand the same instance to every dictionary of one source
        return new GroupStyle { HeaderTemplate = shared.HeaderTemplate, HidesIfEmpty = shared.HidesIfEmpty };
    }

    private Popup? popup;
    private UIElement? dropDown;
    private Button? dropDownButton;
    private TextBox? textBox;
    private ContentPresenter? contentPresenter;

    /// <summary>
    /// What <see cref="Control.IsTabStop"/> was before the box became editable, which hands the tab stop over to the text box.
    /// </summary>
    private bool? isTabStopWhenNotEditable;

    /// <summary>
    /// The header whose text the names of the fields follow, when the header is a <see cref="TextBlock"/>.
    /// </summary>
    private TextBlock? headerBlock;

    private long headerTextToken;

    /// <summary>
    /// Whether the selection changes because of the text that the user types, which must stay as it is typed.
    /// </summary>
    private bool isSelectingTypedText;

    /// <summary>
    /// The text that the box wrote into the text box, until another text arrives there.
    /// </summary>
    private string? writtenText;

    /// <summary>
    /// Whether the box used the key that is down.
    /// </summary>
    private bool isKeyUsed;

    /// <summary>
    /// The first item of every text, ignoring case, and its index, for the search by the typed text. It is built by the first search and dropped when the items or their texts change.
    /// </summary>
    private Dictionary<string, (object Item, int Index)>? itemsByText;

    /// <summary>
    /// The number of the changes that the items of that search reported.
    /// </summary>
    private int textChanges;

    /// <summary>
    /// What stops watching the changes of the texts of that search.
    /// </summary>
    private readonly List<Action> stopWatchingItems = [];

    /// <summary>
    /// What stops watching the changes of the text of the selected item.
    /// </summary>
    private readonly List<Action> stopWatchingSelection = [];

    /// <summary>
    /// How long the next character can take and still belong to the text that is being typed into a box that is not editable.
    /// </summary>
    private static readonly TimeSpan TypingPause = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The text that is being typed into a box that is not editable.
    /// </summary>
    private string typedText = string.Empty;

    private long typedAt;

    /// <summary>
    /// The index of the item that the typed text leads to, which gets the focus as soon as the drop-down is open, or -1.
    /// </summary>
    private int typedIndex = -1;

    private readonly BindingEvaluator bindingEvaluator = new();

    /// <summary>
    /// A step of a property path, a property, an attached property in parentheses or an indexer: "Rooms[0].Name" reads Rooms, then its item at 0, then Name.
    /// </summary>
    private static readonly Regex PathStep = new(@"\([^)]*\)|\[[^\]]*\]|[^.\[]+", RegexOptions.CultureInvariant);

#if HAS_UNO
    /// <summary>
    /// Whether the containers of the items are going to be built anew.
    /// </summary>
    private bool isRebuildPending;

    /// <summary>
    /// Stops observing the groups of the source, or <see langword="null"/> when the box observes none.
    /// </summary>
    private Action? stopObservingGroups;

    /// <summary>
    /// The item of the drop-down that has the focus, with its group and its place in that group, or <see langword="null"/> when the focus is not on an item.
    /// Equal values of several groups are one item, which only the group tells apart.
    /// </summary>
    private (object? Item, object? Group, int IndexInGroup, FocusState FocusState)? focusedRow;

    /// <summary>
    /// The groups of the source that the box observes, each with its items.
    /// </summary>
    private IReadOnlyList<(object Group, IObservableVector<object> GroupItems)> observedGroups = [];
#endif

    #region IsDropDownOpen

    /// <summary>
    /// Identifies the IsDropDownOpen dependency property.
    /// </summary>
    public static readonly DependencyProperty IsDropDownOpenProperty =
        DependencyProperty.Register(nameof(IsDropDownOpen), typeof(bool), typeof(GroupedComboBox),
            new(false, new PropertyChangedCallback(OnIsDropDownOpenChanged)));

    /// <summary>
    /// Gets or sets a value that indicates whether the drop-down portion of the GroupedComboBox
    /// is currently open.
    /// </summary>
    public bool IsDropDownOpen
    {
        get => (bool)GetValue(IsDropDownOpenProperty);
        set => SetValue(IsDropDownOpenProperty, value);
    }

    /// <summary>
    /// Handles changes to the IsDropDownOpen property.
    /// </summary>
    private static void OnIsDropDownOpenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        GroupedComboBox target = (GroupedComboBox)d;
        bool oldIsDropDownOpen = (bool)e.OldValue;
        bool newIsDropDownOpen = (bool)e.NewValue;
        target.OnIsDropDownOpenChanged(oldIsDropDownOpen, newIsDropDownOpen);
    }

    /// <summary>
    /// Provides derived classes an opportunity to handle changes to the IsDropDownOpen property.
    /// </summary>
    protected virtual void OnIsDropDownOpenChanged(bool oldIsDropDownOpen, bool newIsDropDownOpen)
    {
        if (!newIsDropDownOpen) ForgetTypedText();
        if (popup is null) return;

        // The popup gives the focus back to the element that had it when it opened, so the box takes the focus before that, for example when it is opened with the mouse.
        // The focus goes back before the popup closes, while it is still known that the drop-down has it
        if (newIsDropDownOpen ? !IsFocusWithin(this) : IsFocusWithin(dropDown)) FocusTarget?.Focus(FocusState.Programmatic);

        // The change of the focus can have changed the property by now
        popup.IsOpen = IsDropDownOpen;
        UpdateFocusState();
    }

    #endregion IsDropDownOpen

    #region PlaceholderText

    /// <summary>
    /// Identifies the PlaceholderText dependency property.
    /// </summary>
    public static readonly DependencyProperty PlaceholderTextProperty =
        DependencyProperty.Register(nameof(PlaceholderText), typeof(string), typeof(GroupedComboBox), new(string.Empty));

    /// <summary>
    /// Gets or sets the text that is displayed in the control until the value is changed
    /// by a user action or some other operation.
    /// </summary>
    public string PlaceholderText
    {
        get => (string)GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    #endregion PlaceholderText

    #region TextBoxStyle

    /// <summary>
    /// Identifies the TextBoxStyle dependency property.
    /// </summary>
    public static readonly DependencyProperty TextBoxStyleProperty =
        DependencyProperty.Register(nameof(TextBoxStyle), typeof(Style), typeof(GroupedComboBox), new((Style?)null));

    /// <summary>
    /// Gets or sets the style of the TextBox in the ComboBox when the ComboBox is editable.
    /// </summary>
    public Style? TextBoxStyle
    {
        get => (Style?)GetValue(TextBoxStyleProperty);
        set => SetValue(TextBoxStyleProperty, value);
    }

    #endregion TextBoxStyle

    #region IsEditable

    /// <summary>
    /// Identifies the IsEditable dependency property.
    /// </summary>
    public static readonly DependencyProperty IsEditableProperty =
     DependencyProperty.Register(
         nameof(IsEditable),
         typeof(bool),
         typeof(GroupedComboBox),
         new PropertyMetadata(true, OnIsEditableChanged));

    private static void OnIsEditableChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (GroupedComboBox)d;
        control.OnIsEditableChanged((bool)e.OldValue, (bool)e.NewValue);
    }

    /// <summary>
    /// Gets or sets a value that indicates whether the ComboBox is editable.
    /// </summary>
    public bool IsEditable
    {
        get => (bool)GetValue(IsEditableProperty);
        set => SetValue(IsEditableProperty, value);
    }

    protected virtual void OnIsEditableChanged(bool oldValue, bool newValue)
    {
        UpdateTabStop();
        UpdatePlaceholder();
        UpdateFocusState();
    }

    #endregion IsEditable

    #region TextMemberPath

    /// <summary>
    /// Identifies the TextMemberPath dependency property.
    /// </summary>
    public static readonly DependencyProperty TextMemberPathProperty =
        DependencyProperty.Register(nameof(TextMemberPath), typeof(string), typeof(GroupedComboBox), new(string.Empty));

    /// <summary>
    /// Gets or sets the path of the text of an item. It is for items with an <see cref="ItemsControl.ItemTemplate"/>, which cannot be used together with <see cref="ItemsControl.DisplayMemberPath"/>: the typed text is compared with it, and an editable box shows it.
    /// </summary>
    public string TextMemberPath
    {
        get => (string)GetValue(TextMemberPathProperty);
        set => SetValue(TextMemberPathProperty, value);
    }

    #endregion TextMemberPath

    #region Description

    /// <summary>
    /// Identifies the Description dependency property.
    /// </summary>
    public static readonly DependencyProperty DescriptionProperty =
        DependencyProperty.Register(nameof(Description), typeof(object), typeof(GroupedComboBox), new(null));

    /// <summary>
    /// Gets or sets the text that is displayed in the control until the value is changed
    /// by a user action or some other operation.
    /// </summary>
    public object? Description
    {
        get => (object?)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    #endregion Description

    #region LightDismissOverlayMode

    /// <summary>
    /// Gets or sets a value that specifies whether the area outside of a light-dismiss UI is darkened.
    /// </summary>
    public LightDismissOverlayMode LightDismissOverlayMode
    {
        get => (LightDismissOverlayMode)GetValue(LightDismissOverlayModeProperty);
        set => SetValue(LightDismissOverlayModeProperty, value);
    }

    /// <summary>
    /// Identifies the LightDismissOverlayMode dependency property.
    /// </summary>
    public static DependencyProperty LightDismissOverlayModeProperty { get; } =
        DependencyProperty.Register(
            nameof(LightDismissOverlayMode), typeof(LightDismissOverlayMode), typeof(GroupedComboBox), new(LightDismissOverlayMode.Auto));

    #endregion LightDismissOverlayMode

    #region PlaceholderForeground

    /// <summary>
    /// Identifies the PlaceholderForeground dependency property.
    /// </summary>
    public static DependencyProperty PlaceholderForegroundProperty =
         DependencyProperty.Register(nameof(PlaceholderForeground), typeof(Brush), typeof(GroupedComboBox), new(null));

    /// <summary>
    /// Gets or sets a brush that describes the color of placeholder text.
    /// </summary>
    public Brush? PlaceholderForeground
    {
        get => (Brush?)GetValue(PlaceholderForegroundProperty);
        set => SetValue(PlaceholderForegroundProperty, value);
    }

    #endregion

    public GroupedComboBox()
    {
        DefaultStyleKey = typeof(GroupedComboBox);

        // A combo box starts empty, so it does not follow the current item of a collection view, which is the first one
        IsSynchronizedWithCurrentItem = false;
        // The click on an item is what closes the drop-down, because a click on the selected item changes no selection
        IsItemClickEnabled = true;
        SingleSelectionFollowsFocus = false;

        // An event instead of the override, because Uno does not call the override of this method in a class of another assembly
        PreviewKeyDown += OnPreviewKeyDown;
        CharacterReceived += OnTyped;
        SelectionChanged += (_, _) => UpdateDisplay(keepText: isSelectingTypedText);
        RegisterPropertyChangedCallback(HeaderProperty, (_, _) => ObserveHeader());
        RegisterPropertyChangedCallback(AutomationProperties.NameProperty, (_, _) => UpdateFieldNames());
        RegisterPropertyChangedCallback(ItemTemplateSelectorProperty, (_, _) => UpdateDisplay(keepText: true));
        ItemClick += OnItemClick;
        IsEnabledChanged += (_, _) =>
        {
            if (!IsEnabled) IsDropDownOpen = false;
        };
        Unloaded += (_, _) =>
        {
            IsDropDownOpen = false;
            // The items can live longer than the box
            ForgetTexts();
            StopWatching(stopWatchingSelection);
        };
        // The box does not watch its selection while it is unloaded, so the selection can have been renamed meanwhile
        Loaded += (_, _) => RefreshDisplay();
        SizeChanged += (_, _) => UpdateDropDownWidth();
        Items.VectorChanged += (_, _) => ForgetTexts();
#if HAS_UNO
        // Uno reports no change of Items when the items of a group change, so the box observes the groups itself
        RegisterPropertyChangedCallback(ItemsSourceProperty, (_, _) => ObserveGroups());
        Loaded += (_, _) => ObserveGroups();
        Unloaded += (_, _) => StopObservingGroups();
#endif
        RegisterPropertyChangedCallback(DisplayMemberPathProperty, (_, _) => OnTextPathChanged());
        RegisterPropertyChangedCallback(TextMemberPathProperty, (_, _) => OnTextPathChanged());
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new GroupedComboBoxAutomationPeer(this);

    /// <summary>
    /// The part that has the focus while the drop-down is closed.
    /// </summary>
    private Control? FocusTarget => IsEditable ? textBox : this;

    /// <inheritdoc/>
    protected override void OnApplyTemplate()
    {
#pragma warning disable Uno0001 // Uno has no GroupStyleSelector, so it is null there, which is right
        if (GroupStyle.Count == 0 && GroupStyleSelector is null) GroupStyle.Add(CreateDefaultGroupStyle());
#pragma warning restore Uno0001

        DetachTemplateParts();

        base.OnApplyTemplate();

        popup = GetTemplateChild(Popup) as Popup;
        dropDown = popup?.Child;
        textBox = GetTemplateChild(EditableText) as TextBox;
        dropDownButton = GetTemplateChild(DropDownButton) as Button;
        contentPresenter = GetTemplateChild(ContentPresenter) as ContentPresenter;
        AttachTemplateParts();

        UpdateDropDownWidth();
        UpdateTabStop();
        UpdateDisplay(keepText: false);
        UpdateFieldNames();
        UpdateFocusState();
        if (popup is not null) popup.IsOpen = IsDropDownOpen;
    }

    private void AttachTemplateParts()
    {
        if (popup is not null)
        {
            popup.Opened += OnPopupOpened;
            popup.Closed += OnPopupClosed;
        }
        if (dropDown is not null)
        {
            dropDown.PreviewKeyDown += OnPreviewKeyDown;
            dropDown.CharacterReceived += OnTyped;
            dropDown.LostFocus += OnDropDownLostFocus;
#if HAS_UNO
            dropDown.GotFocus += OnDropDownGotFocus;
#endif
        }
        if (textBox is not null) textBox.TextChanged += OnTextChanged;
        if (dropDownButton is not null) dropDownButton.Click += OnDropDownButtonClick;
        if (contentPresenter is not null) contentPresenter.Tapped += OnFieldTapped;
    }

    private void DetachTemplateParts()
    {
        if (popup is not null)
        {
            popup.Opened -= OnPopupOpened;
            popup.Closed -= OnPopupClosed;
            popup.IsOpen = false;
        }
        if (dropDown is not null)
        {
            dropDown.PreviewKeyDown -= OnPreviewKeyDown;
            dropDown.CharacterReceived -= OnTyped;
            dropDown.LostFocus -= OnDropDownLostFocus;
#if HAS_UNO
            dropDown.GotFocus -= OnDropDownGotFocus;
#endif
        }
        if (textBox is not null) textBox.TextChanged -= OnTextChanged;
        if (dropDownButton is not null) dropDownButton.Click -= OnDropDownButtonClick;
        if (contentPresenter is not null) contentPresenter.Tapped -= OnFieldTapped;
    }

    /// <summary>
    /// Makes the drop-down at least as wide as the box. The template cannot do it, because the box may have no <see cref="FrameworkElement.Width"/>, only an actual one.
    /// </summary>
    private void UpdateDropDownWidth()
    {
        if (dropDown is FrameworkElement panel) panel.MinWidth = ActualWidth;
    }

    #region Display

    /// <summary>
    /// Shows the selected item in both fields, whichever of them is visible.
    /// </summary>
    /// <param name="keepText">Whether to leave the text of the text box as it is.</param>
    private void UpdateDisplay(bool keepText)
    {
        var content = ContentOf(SelectedItem);
        WatchSelection(IsLoaded ? SelectedItem : null);
        var text = GetItemText(SelectedItem);
        if (textBox is not null && !keepText)
        {
            if (textBox.Text != text)
            {
                textBox.Text = text;
                textBox.Select(textBox.Text.Length, 0);
            }

            // The text box can change what it gets, a line break for one, and Uno reports the change later.
            // A text that is there already counts as written too, so that it follows its item
            writtenText = textBox.Text;
        }
        if (contentPresenter is not null)
        {
            // Without content the template would show the data context that the box inherits from the page
            // An item that is its own container can have a template of its own, which its row in the drop-down uses too
            var row = SelectedItem as GroupedComboBoxItem;
            // An element stays in its row of the drop-down, one element cannot be in two places, so the field shows its text. No template of the items fits a text
            var isElement = content is UIElement;
            contentPresenter.ContentTemplate = SelectedItem is null || isElement
                ? null
                : row?.ContentTemplate ?? row?.ContentTemplateSelector?.SelectTemplate(content, contentPresenter)
                    ?? ItemTemplate ?? ItemTemplateSelector?.SelectTemplate(SelectedItem, contentPresenter);
            // Without a template the presenter cannot follow DisplayMemberPath, and it reads the text of its content only once
            var showsText = isElement || SelectedItem is not null && contentPresenter.ContentTemplate is null;
            contentPresenter.Content = showsText ? text : content;
        }
        UpdatePlaceholder();
    }

    /// <inheritdoc/>
    protected override void OnItemTemplateChanged(DataTemplate oldItemTemplate, DataTemplate newItemTemplate)
    {
        base.OnItemTemplateChanged(oldItemTemplate, newItemTemplate);
        UpdateDisplay(keepText: true);
    }

    /// <summary>
    /// A <see cref="TextBlock"/> header can change its text without the header changing.
    /// </summary>
    private void ObserveHeader()
    {
        headerBlock?.UnregisterPropertyChangedCallback(TextBlock.TextProperty, headerTextToken);
        headerBlock = Header as TextBlock;
        headerTextToken = headerBlock?.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => UpdateFieldNames()) ?? 0;
        UpdateFieldNames();
    }

    /// <summary>
    /// The fields have no header of their own, so they are named after the header of the box unless the app names the box.
    /// </summary>
    private void UpdateFieldNames()
    {
        var name = AutomationProperties.GetName(this);
        if (string.IsNullOrEmpty(name)) name = HeaderText;

        if (textBox is not null) AutomationProperties.SetName(textBox, name);
        if (contentPresenter is not null) AutomationProperties.SetName(contentPresenter, name);
    }

    /// <summary>
    /// The text of the header, which names the box when the app does not.
    /// </summary>
    internal string HeaderText => Header switch
    {
        string text => text,
        TextBlock block => block.Text,
        _ => string.Empty,
    };

    private void UpdatePlaceholder()
    {
        var isEmpty = IsEditable ? string.IsNullOrEmpty(textBox?.Text) : SelectedItem is null;
        VisualStateManager.GoToState(this, isEmpty ? PlaceholderVisible : PlaceholderCollapsed, false);
    }

    private void WatchSelection(object? selection)
    {
        // A step of the path can be another object by now
        StopWatching(stopWatchingSelection);
        if (selection is not null) WatchTextSources(selection, OnSelectionTextChanged, stopWatchingSelection);
    }

    /// <summary>
    /// Watches everything that the text of an item is read from: the content of its row when it is its own container, that content and the steps of the path of its text before the value.
    /// </summary>
    private void WatchTextSources(object item, Action onChange, List<Action> stopWatching)
    {
        if (item is GroupedComboBoxItem row)
        {
            var token = row.RegisterPropertyChangedCallback(ContentControl.ContentProperty, (_, _) => onChange());
            stopWatching.Add(() => row.UnregisterPropertyChangedCallback(ContentControl.ContentProperty, token));
        }

        PropertyChangedEventHandler handler = (_, _) => onChange();
        var source = ContentOf(item);
        var steps = PathStep.Matches(TextPath);
        for (var read = 0; source is not null; read++)
        {
            if (source is INotifyPropertyChanged observable)
            {
                observable.PropertyChanged += handler;
                stopWatching.Add(() => observable.PropertyChanged -= handler);
            }
            // A TextBlock reports no change through INotifyPropertyChanged
            if (source is TextBlock block)
            {
                var token = block.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => onChange());
                stopWatching.Add(() => block.UnregisterPropertyChangedCallback(TextBlock.TextProperty, token));
            }
            // What the last step gives is the text itself
            if (read >= steps.Count - 1) return;

            source = bindingEvaluator.GetValue(source, steps[read].Value);
        }
    }

    private static void StopWatching(List<Action> stopWatching)
    {
        foreach (var stop in stopWatching) stop();
        stopWatching.Clear();
    }

    // A text that the user typed stays, the one that the box wrote follows its item
    private void RefreshDisplay() => UpdateDisplay(keepText: textBox?.Text != writtenText);

    // An item can report a change on any thread
    private void OnSelectionTextChanged() => DispatcherQueue.TryEnqueue(RefreshDisplay);

    /// <summary>
    /// What the fields show for an item: the content of an item that is its own container.
    /// </summary>
    private static object? ContentOf(object? item) => item is GroupedComboBoxItem row ? row.Content : item;

    private string GetItemText(object? item) => ContentOf(item) switch
    {
        null => string.Empty,
        TextBlock block => block.Text,
        var content => GetDisplayMemberValue(content) ?? string.Empty,
    };

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        UpdatePlaceholder();

        // The text of the selected item needs no search, which could find another item with the same text
        var text = textBox!.Text;

        // The text that the box wrote itself needs no search either
        if (text == writtenText) return;
        writtenText = null;

        if (IsSameText(text, GetItemText(SelectedItem))) return;

        isSelectingTypedText = true;
        try
        {
            SelectedItem = FindItem(text);
        }
        finally
        {
            isSelectingTypedText = false;
        }
    }

    private object? FindItem(string text)
    {
        var isFound = ItemsByText().TryGetValue(text, out var found);
        if (isFound && !IsSameText(GetItemText(found.Item), text))
        {
            // The text of the item changed without a notification
            ForgetTexts();
            isFound = ItemsByText().TryGetValue(text, out found);
        }

        if (!isFound) return null;

        // The lookup holds the first item with a text, which may be one that cannot be selected.
        // The container is found by the index, because an equal item can have another text and another container
        var (item, index) = found;
        return IsSelectable((object?)ContainerFromIndex(index) ?? item) ? item : FindSelectableItem(text);
    }

    private Dictionary<string, (object Item, int Index)> ItemsByText()
    {
        if (itemsByText is { } known) return known;

        for (var isSecondRead = false; ; isSecondRead = true)
        {
            var changes = Volatile.Read(ref textChanges);
            var found = ReadTexts();
            Interlocked.Exchange(ref itemsByText, found);
            if (changes == Volatile.Read(ref textChanges)) return found;

            // A change that was reported during the read can be missing from it, so it is read again and is not kept after a second such change
            itemsByText = null;
            if (isSecondRead) return found;
        }
    }

    private Dictionary<string, (object Item, int Index)> ReadTexts()
    {
        ForgetTexts();
        Dictionary<string, (object Item, int Index)> found = new(StringComparer.InvariantCultureIgnoreCase);
        foreach (var (index, item) in Items.Index())
        {
            if (item is null) continue;

            // Watched before it is read, so that no change of it is lost
            WatchTextSources(item, OnItemTextChanged, stopWatchingItems);
            found.TryAdd(GetItemText(item), (item, index));
        }

        return found;
    }

    // Only drops the search, because an item can report a change on any thread
    private void OnItemTextChanged()
    {
        Interlocked.Increment(ref textChanges);
        itemsByText = null;
    }

    private void ForgetTexts()
    {
        itemsByText = null;
        StopWatching(stopWatchingItems);
    }

    private object? FindSelectableItem(string text) => Items.Where((item, index) => IsSameText(GetItemText(item), text) && CanSelectItem(index)).FirstOrDefault();

    private static bool IsSameText(string one, string other) => string.Equals(one, other, StringComparison.InvariantCultureIgnoreCase);

    /// <summary>
    /// The path of the text of an item, or an empty string when the item itself gives it.
    /// </summary>
    private string TextPath => string.IsNullOrEmpty(TextMemberPath) ? DisplayMemberPath ?? string.Empty : TextMemberPath;

    private void OnTextPathChanged()
    {
        ForgetTexts();
        UpdateDisplay(keepText: SelectedItem is null);
    }

    /// <summary>
    /// The text of an item: the value of its <see cref="TextMemberPath"/> or its <see cref="ItemsControl.DisplayMemberPath"/> when the box has one.
    /// </summary>
    public string? GetDisplayMemberValue(object item)
    {
        if (item is null)
            return null;
        if (TextPath is { Length: > 0 } path)
        {
            var value = bindingEvaluator.Evaluate(item, path);
            if (value is not null)
                return value.ToString();
        }
        return item.ToString();
    }

    #endregion Display

    #region Focus

    /// <inheritdoc/>
    /// <remarks>
    /// The base class is not called, here and when the focus is lost: it moves the focus on to the item that had it last, which the box does itself, and WinUI fails with an access violation there when a grouped source was replaced by null or by a plain list meanwhile. The event of a lost focus comes later in WinUI, when the box can have the focus again.
    /// </remarks>
    protected override void OnGotFocus(RoutedEventArgs e)
    {
        // A property of an item can change its text without a change of the items
        ForgetTexts();
        UpdateFocusState();
    }

    /// <inheritdoc/>
    protected override void OnLostFocus(RoutedEventArgs e)
    {
        CloseDropDownWithoutFocus();
        UpdateFocusState();
    }

    private void OnDropDownLostFocus(object sender, RoutedEventArgs e)
    {
#if HAS_UNO
        // The next item that gets the focus is remembered again. An item whose container is removed with the focus loses it without this event
        focusedRow = null;
#endif
        CloseDropDownWithoutFocus();
    }

    private void CloseDropDownWithoutFocus()
    {
        // While the popup is not open yet, the focus only passes another element: a drop-down that closes for this one gives it back there
        if (!IsDropDownOpen || popup is not { IsOpen: true }) return;
        if (GetFocusedElement() is not UIElement focused || IsFocusWithin(this) || IsFocusWithin(dropDown)) return;

        var focusState = focused.FocusState;
        IsDropDownOpen = false;

        // The popup of Uno gives the focus back to the element that had it when the popup opened, even if the focus is somewhere else by now
        if (!ReferenceEquals(GetFocusedElement(), focused)) focused.Focus(focusState);
    }

    /// <summary>
    /// The box looks focused while its drop-down is open too, although the focus is in the drop-down then. The text box of an editable box shows the focus only while it has it itself.
    /// </summary>
    private void UpdateFocusState()
    {
        var state = !IsDropDownOpen && !IsFocusWithin(this) ? "Unfocused"
            : !IsEditable ? "FocusedNotEditable"
            : IsDropDownOpen && !IsFocusWithin(textBox) ? "FocusedEditableDropDown"
            : "FocusedEditable";
        VisualStateManager.GoToState(this, state, true);
    }

    /// <summary>
    /// An editable box is no tab stop itself, because its text box is one.
    /// </summary>
    private void UpdateTabStop()
    {
        if (IsEditable)
        {
            isTabStopWhenNotEditable ??= IsTabStop;
            IsTabStop = false;
        }
        else if (isTabStopWhenNotEditable is { } isTabStop)
        {
            IsTabStop = isTabStop;
            isTabStopWhenNotEditable = null;
        }
    }

    private DependencyObject? GetFocusedElement() =>
        XamlRoot is null ? null : FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;

    private bool IsFocusWithin(UIElement? ancestor)
    {
        if (ancestor is null) return false;

        for (var element = GetFocusedElement(); element is not null; element = VisualTreeHelper.GetParent(element))
        {
            if (ReferenceEquals(element, ancestor)) return true;
        }

        return false;
    }

    /// <summary>
    /// The index of the item whose container has the focus, or -1.
    /// </summary>
    private int GetFocusedIndex()
    {
        for (var element = GetFocusedElement(); element is not null; element = VisualTreeHelper.GetParent(element))
        {
            if (element is SelectorItem container) return IndexFromContainer(container);
        }

        return -1;
    }

    private void FocusItem(int index, FocusState focusState) => (ContainerFromIndex(index) as Control)?.Focus(focusState);

    private bool CanFocusItem(int index) => ContainerFromIndex(index) is Control { IsEnabled: true, IsTabStop: true, Visibility: Visibility.Visible };

    /// <summary>
    /// The first item from the index on in the direction of the step whose container can take the focus, or -1.
    /// </summary>
    private int FindFocusableItem(int start, int step)
    {
        for (var index = start; index >= 0 && index < Items.Count; index += step)
        {
            if (CanFocusItem(index)) return index;
        }

        return -1;
    }

    /// <summary>
    /// The item that takes the focus when the drop-down gets it: the selected item, or the first one, or the nearest one after it that can take the focus, or else the nearest one before it.
    /// </summary>
    private int FindStartItem()
    {
        var start = Math.Max(SelectedIndex, 0);
        var next = FindFocusableItem(start, 1);
        return next >= 0 ? next : FindFocusableItem(start - 1, -1);
    }

    #endregion Focus

    #region Drop-down

    private void OnDropDownButtonClick(object sender, RoutedEventArgs e) => IsDropDownOpen = !IsDropDownOpen;

    private void OnFieldTapped(object sender, TappedRoutedEventArgs e) => IsDropDownOpen = !IsDropDownOpen;

    private void OnPopupOpened(object? sender, object e)
    {
        // The containers appear with the first layout of the drop-down
        dropDown?.UpdateLayout();
        if (typedIndex >= 0 && !CanSelectItem(typedIndex))
        {
            // Without a container it was not known that the item is disabled
            typedIndex = FindTypedItem(SelectedIndex);
            if (typedIndex < 0)
            {
                IsDropDownOpen = false;
                return;
            }
        }

        var isTyped = typedIndex >= 0 && CanFocusItem(typedIndex);
        var start = isTyped ? typedIndex : FindStartItem();
        if (start < 0)
        {
            FocusTarget?.Focus(FocusState.Programmatic);
            return;
        }

        FocusItem(start, isTyped ? FocusState.Keyboard : FocusState.Programmatic);
        ScrollToItem(start);
    }

    /// <summary>
    /// Scrolls the drop-down so that the item is in the middle of it, as far as its other items allow that, like a <see cref="ComboBox"/> does when it opens.
    /// </summary>
    private void ScrollToItem(int index) =>
        (ContainerFromIndex(index) as UIElement)?.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = 0.5 });

    private void OnPopupClosed(object? sender, object e)
    {
        // WinUI raises the event later, when the drop-down can be open again
        if (popup is { IsOpen: false }) IsDropDownOpen = false;
    }

    /// <summary>
    /// Selects the item, unless the index is -1, and closes the drop-down. The order matters: an item that gets selected while the box has the focus takes the focus away from the box.
    /// </summary>
    private void AcceptItem(int index)
    {
        if (index >= 0) SelectedIndex = index;
        IsDropDownOpen = false;

        // Without an item to accept the typed text stays
        if (index >= 0) UpdateDisplay(keepText: false);
    }

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        var index = IndexOfClickedItem(e.ClickedItem);

        if (!IsKeyDown(VirtualKey.Control))
        {
            AcceptItem(index);
            return;
        }

        // The base class selects the clicked item after this event, and with Ctrl down it clears the selection of an item that is selected already, so the box accepts the item after that
        var item = e.ClickedItem;
        DispatcherQueue.TryEnqueue(() => AcceptItem(CurrentIndexOf(item, index)));
    }

    /// <summary>
    /// The index of an item that had the given index: another one when the items changed since then, and -1 when the item is gone. An item that is only equal to it is another item.
    /// </summary>
    private int CurrentIndexOf(object item, int index) =>
        index >= 0 && index < Items.Count && IsSameItem(Items[index], item) ? index : IndexOfSameItem(Items.ToList(), item);

    /// <summary>
    /// Whether two references mean one item. Equal objects of a source are different rows, a value has no identity of its own.
    /// </summary>
    private static bool IsSameItem(object? one, object? other) => one is ValueType ? one.Equals(other) : ReferenceEquals(one, other);

    private static int IndexOfSameItem(List<object> items, object item) => items.FindIndex(candidate => IsSameItem(candidate, item));

    /// <summary>
    /// The index of the item itself, or of an equal one when the source has other objects by now, and -1 when there is none.
    /// </summary>
    private int IndexOfItem(object? item)
    {
        // Items of Uno does not find a row of a grouped source that is its own container
        var items = Items.ToList();
        var index = items.FindIndex(candidate => IsSameItem(candidate, item));
        return index >= 0 ? index : items.IndexOf(item);
    }

    /// <summary>
    /// The index of the clicked item. A click focuses the item first, which tells it apart from an equal item of another group.
    /// </summary>
    private int IndexOfClickedItem(object item)
    {
        var focusedIndex = GetFocusedIndex();
        return focusedIndex >= 0 && IsSameItem(Items[focusedIndex], item) ? focusedIndex : IndexOfItem(item);
    }

#if HAS_UNO
    /// <summary>
    /// Observes the groups of a grouped source while the box is loaded, so that a source that lives longer does not keep the box alive.
    /// </summary>
    private void ObserveGroups()
    {
        StopObservingGroups();
        if (!IsLoaded || ItemsSource is not ICollectionView { CollectionGroups: { } groups }) return;

        var observed = groups.OfType<ICollectionViewGroup>().Select(group => (group.Group, group.GroupItems)).ToList();
        observedGroups = observed;
        groups.VectorChanged += OnGroupsChanged;
        foreach (var (_, items) in observed) items.VectorChanged += OnGroupItemsChanged;
        stopObservingGroups = () =>
        {
            groups.VectorChanged -= OnGroupsChanged;
            foreach (var (_, items) in observed) items.VectorChanged -= OnGroupItemsChanged;
        };

        // Uno applied the changes made while nothing observed the groups in the same wrong way
        RebuildGroupedContainers();
    }

    private void StopObservingGroups()
    {
        stopObservingGroups?.Invoke();
        stopObservingGroups = null;
        observedGroups = [];
    }

    private void OnGroupsChanged(IObservableVector<object> sender, IVectorChangedEventArgs e)
    {
        ForgetTexts();
        ObserveGroups();
    }

    private void OnGroupItemsChanged(IObservableVector<object> sender, IVectorChangedEventArgs e)
    {
        ForgetTexts();
        MoveFocusedRow(sender, e);
        RebuildGroupedContainers();
    }

    /// <summary>
    /// Keeps the focused row at its item when an item of its group is added or removed before it.
    /// </summary>
    private void MoveFocusedRow(IObservableVector<object> groupItems, IVectorChangedEventArgs change)
    {
        if (focusedRow is not { } row || !observedGroups.Any(other => ReferenceEquals(other.GroupItems, groupItems) && ReferenceEquals(other.Group, row.Group))) return;

        var shift = change.CollectionChange switch
        {
            CollectionChange.ItemInserted when change.Index <= row.IndexInGroup => 1,
            CollectionChange.ItemRemoved when change.Index < row.IndexInGroup => -1,
            _ => 0,
        };
        focusedRow = row with { IndexInGroup = row.IndexInGroup + shift };
    }

    /// <summary>
    /// Remembers the focused item for a change of a group: Uno can give its container the index of another item then, or remove the container.
    /// </summary>
    private void OnDropDownGotFocus(object sender, RoutedEventArgs e)
    {
        var index = GetFocusedIndex();
        if (index < 0) return;

        var focusState = (GetFocusedElement() as Control)?.FocusState ?? FocusState.Programmatic;
        var (group, indexInGroup) = PlaceInGroups(index);
        focusedRow = (Items[index], group, indexInGroup, focusState);
    }

    /// <summary>
    /// The group of the item at an index and the place of the item in that group, or no group when the box observes none.
    /// </summary>
    private (object? Group, int IndexInGroup) PlaceInGroups(int index)
    {
        foreach (var (group, groupItems) in observedGroups)
        {
            if (index < groupItems.Count) return (group, index);
            index -= groupItems.Count;
        }

        return (null, -1);
    }

    /// <summary>
    /// The index of the row at its place in its group, or of the same item anywhere when the place holds another item by now, and -1 when there is none.
    /// </summary>
    private int IndexOfRow(object? item, object? group, int indexInGroup)
    {
        var index = observedGroups.TakeWhile(other => !ReferenceEquals(other.Group, group)).Sum(other => other.GroupItems.Count) + indexInGroup;
        return indexInGroup >= 0 && index < Items.Count && IsSameItem(Items[index], item) ? index : IndexOfItem(item);
    }

    /// <summary>
    /// Builds the containers of the items anew after a change of a grouped source.
    /// </summary>
    /// <remarks>
    /// In a panel that does not virtualize, Uno applies a change of a group at its index within that group instead of its index among all the items, so a change of any group but the first one shows wrong items.
    /// A new <see cref="ItemsControl.ItemTemplateSelector"/> makes Uno build all the containers again, and so does the return of the old one.
    /// </remarks>
    private void RebuildGroupedContainers()
    {
        if (isRebuildPending) return;

        // One rebuild is enough for all the changes of one turn of the UI thread
        isRebuildPending = DispatcherQueue.TryEnqueue(() =>
        {
            isRebuildPending = false;

            var row = focusedRow;

            var selector = ReadLocalValue(ItemTemplateSelectorProperty);
            ItemTemplateSelector = new DataTemplateSelector();
            if (selector == DependencyProperty.UnsetValue) ClearValue(ItemTemplateSelectorProperty);
            else SetValue(ItemTemplateSelectorProperty, selector);

            // An open drop-down has the focus on an item. The containers that were rebuilt leave it on the popup, which is in the box,
            // so only a focus that was not on an item before can stay where it is in the box
            if (!IsDropDownOpen || row is null && IsFocusWithin(this)) return;

            dropDown?.UpdateLayout();
            var index = row is { } focused ? IndexOfRow(focused.Item, focused.Group, focused.IndexInGroup) : -1;
            FocusItem(index >= 0 ? index : FindStartItem(), row?.FocusState ?? FocusState.Programmatic);
        });
    }

#endif
    #endregion Drop-down

    #region Keyboard

    /// <summary>
    /// Handles the keys of the box and of its drop-down, whose popup is not inside the box in the visual tree, before the text box, the scroll viewer or an item can use them.
    /// </summary>
    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Handled) return;

        isKeyUsed = HandleKey(e.Key);
        e.Handled = isKeyUsed;

        // The next text starts from the item that the key led to
        if (isKeyUsed && e.Key is not VirtualKey.Space) ForgetTypedText();
    }

    /// <summary>
    /// Keeps the keys from the base class, which moves through the items in their order and selects each of them, and from the parents of the box.
    /// </summary>
    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        // The text box of Uno gets a handled key all the same, and reports it as not handled when the caret has nowhere to go
        if (isKeyUsed) e.Handled = true;
    }

    private bool HandleKey(VirtualKey key)
    {
        var isAltDown = IsKeyDown(VirtualKey.Menu);
        var isControlDown = IsKeyDown(VirtualKey.Control);
        var isShiftDown = IsKeyDown(VirtualKey.Shift);
        if (!isControlDown && !isShiftDown && (isAltDown ? key is VirtualKey.Up or VirtualKey.Down : key is VirtualKey.F4))
        {
            IsDropDownOpen = !IsDropDownOpen;
            return true;
        }

        // A space in the text that is being typed belongs to it, with Shift too, which can still be down after a capital letter
        if (key is VirtualKey.Space && !IsEditable && IsTyping && !isAltDown && !isControlDown)
        {
            SearchFor(' ');
            return true;
        }

        // The other keys with a modifier belong to the text box or to the app, except for Shift+Tab, which leaves the box like Tab
        var isModified = isAltDown || isControlDown || (isShiftDown && key is not VirtualKey.Tab);
        if (isModified) return false;

        return IsDropDownOpen ? HandleDropDownKey(key) : HandleFieldKey(key);
    }

    private bool HandleDropDownKey(VirtualKey key)
    {
        switch (key)
        {
            case VirtualKey.Up or VirtualKey.Down or VirtualKey.Left or VirtualKey.Right:
                FocusNeighbor(key);
                return true;
            case VirtualKey.Home:
                FocusItem(FindFocusableItem(0, 1), FocusState.Keyboard);
                return true;
            case VirtualKey.End:
                FocusItem(FindFocusableItem(Items.Count - 1, -1), FocusState.Keyboard);
                return true;
            case VirtualKey.Enter:
            case VirtualKey.Space when !IsEditable:
                AcceptItem(GetFocusedIndex());
                return true;
            case VirtualKey.Tab:
                // Not handled, so that the focus goes on from the box to the next control
                AcceptItem(GetFocusedIndex());
                return false;
            case VirtualKey.Escape:
                IsDropDownOpen = false;
                return true;
            default:
                return false;
        }
    }

    private bool HandleFieldKey(VirtualKey key)
    {
        switch (key)
        {
            case VirtualKey.Down:
                SelectFrom(SelectedIndex + 1, 1);
                return true;
            case VirtualKey.Up:
                // Without a selection both arrows start from the first item
                if (SelectedIndex < 0) SelectFrom(0, 1);
                else SelectFrom(SelectedIndex - 1, -1);
                return true;
            case VirtualKey.Home when !IsEditable:
                SelectFrom(0, 1);
                return true;
            case VirtualKey.End when !IsEditable:
                SelectFrom(Items.Count - 1, -1);
                return true;
            case VirtualKey.Enter or VirtualKey.Space when !IsEditable:
                IsDropDownOpen = true;
                return true;
            default:
                return false;
        }
    }

    private bool IsTyping => typedText.Length > 0 && Environment.TickCount64 - typedAt < TypingPause.TotalMilliseconds;

    private void ForgetTypedText()
    {
        typedText = string.Empty;
        typedIndex = -1;
    }

    private void OnTyped(UIElement sender, CharacterReceivedRoutedEventArgs e)
    {
        // The key of the space has already done what the space does. AltGr, which types characters, is Ctrl and Alt together
        var isShortcut = IsKeyDown(VirtualKey.Control) != IsKeyDown(VirtualKey.Menu);
        if (e.Handled || IsEditable || isShortcut || e.Character == ' ' || char.IsControl(e.Character)) return;

        SearchFor(e.Character);
        e.Handled = true;
    }

    /// <summary>
    /// Adds a character to the typed text and moves the focus of the drop-down, which opens for it, to the item of that text. Without such an item nothing changes.
    /// </summary>
    private void SearchFor(char character)
    {
        typedText = IsTyping ? typedText + character : character.ToString();
        typedAt = Environment.TickCount64;

        var index = FindTypedItem(IsDropDownOpen ? GetFocusedIndex() : SelectedIndex);
        if (index < 0) return;

        typedIndex = index;
        if (IsDropDownOpen) FocusItem(index, FocusState.Keyboard);
        else IsDropDownOpen = true;
    }

    /// <summary>
    /// The index of the item whose text is the typed one, or else of one that starts with it, or -1. A new text is searched for after the current item and around, so that the same letter leads to one item after another, and a longer text can stay on the current item.
    /// </summary>
    private int FindTypedItem(int currentIndex)
    {
        var start = Math.Max(typedText.Length > 1 ? currentIndex : currentIndex + 1, 0);

        var startsWithText = -1;
        for (var offset = 0; offset < Items.Count; offset++)
        {
            var index = (start + offset) % Items.Count;
            var text = GetItemText(Items[index]);
            if (!text.StartsWith(typedText, StringComparison.InvariantCultureIgnoreCase) || !CanSelectItem(index)) continue;

            if (IsSameText(text, typedText)) return index;
            if (startsWithText < 0) startsWithText = index;
        }

        return startsWithText;
    }

    /// <summary>
    /// Selects the first item that can be selected from the given index on, in the direction of the step. The selection stays when there is none.
    /// </summary>
    private void SelectFrom(int start, int step)
    {
        for (var index = start; index >= 0 && index < Items.Count; index += step)
        {
            if (!CanSelectItem(index)) continue;

            SelectedIndex = index;
            return;
        }
    }

    /// <summary>
    /// Whether the item is enabled and visible. An item that has no container yet counts as such.
    /// </summary>
    private bool CanSelectItem(int index) => IsSelectable((object?)ContainerFromIndex(index) ?? Items[index]);

    private static bool IsSelectable(object element) => element switch
    {
        Control { IsEnabled: false } => false,
        UIElement { Visibility: Visibility.Collapsed } => false,
        _ => true,
    };

    private static bool IsKeyDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    /// <summary>
    /// Moves the focus from the focused item to the nearest one in the direction of the key, and leaves it where it is at the edge of the drop-down.
    /// </summary>
    private void FocusNeighbor(VirtualKey key)
    {
        var focusedIndex = GetFocusedIndex();
        if (focusedIndex < 0)
        {
            FocusItem(FindStartItem(), FocusState.Keyboard);
            return;
        }

        if (GetItemBounds(focusedIndex) is not { } from) return;

        var neighbor = Enumerable.Range(0, Items.Count)
            .Where(index => index != focusedIndex)
            .Select(index => (Index: index, Bounds: GetItemBounds(index)))
            .Where(item => item.Bounds is not null)
            .Select(item => (item.Index, Distance: GetDistance(from, item.Bounds!.Value, key)))
            .Where(item => item.Distance is not null)
            .OrderBy(item => item.Distance)
            .Select(item => (int?)item.Index)
            .FirstOrDefault();
        if (neighbor is { } nearest) FocusItem(nearest, FocusState.Keyboard);
    }

    /// <summary>
    /// The place of an item in the drop-down, or <see langword="null"/> when the item has no container that can take the focus.
    /// </summary>
    private Rect? GetItemBounds(int index) =>
        CanFocusItem(index) && ContainerFromIndex(index) is Control container
            // The cast is for Android, where Uno converts Rect from native types too, and so null does not give the expression the type Rect?
            ? (Rect?)container.TransformToVisual(dropDown).TransformBounds(new Rect(0, 0, container.ActualWidth, container.ActualHeight))
            : null;

    /// <summary>
    /// How far an item is from the focused one in the direction of the key, or <see langword="null"/> when the key does not lead to it. The distance along the direction is compared first.
    /// </summary>
    /// <remarks>
    /// Up and Down stay in the column. Left and Right go to the neighbor column, to the item at the closest height, so that every item can be reached.
    /// </remarks>
    private static (double Along, double Across)? GetDistance(Rect from, Rect to, VirtualKey key)
    {
        // The sizes of the items are rounded to the pixels of the screen, so the neighbors can overlap by a fraction of a pixel
        const double tolerance = 1;

        var along = key switch
        {
            VirtualKey.Up => from.Top - to.Bottom,
            VirtualKey.Down => to.Top - from.Bottom,
            VirtualKey.Left => from.Left - to.Right,
            _ => to.Left - from.Right,
        };
        if (along < -tolerance) return null;

        if (key is VirtualKey.Left or VirtualKey.Right) return (Math.Round(along), Math.Abs(MiddleOf(to) - MiddleOf(from)));

        var isSameColumn = to.Left < from.Right - tolerance && to.Right > from.Left + tolerance;
        return isSameColumn ? (along, 0) : null;
    }

    private static double MiddleOf(Rect bounds) => bounds.Top + (bounds.Height / 2);

    #endregion Keyboard

    /// <inheritdoc/>
    protected override bool IsItemItsOwnContainerOverride(object item)
    {
        return item is GroupedComboBoxItem;
    }

    /// <inheritdoc/>
    protected override DependencyObject GetContainerForItemOverride()
    {
        return new GroupedComboBoxItem();
    }

#if HAS_UNO
    /// <inheritdoc/>
    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        // The base class does the same, but a container that reports it makes Uno select its item again, and that is the first one of equal items
        if (element is GroupedComboBoxItem container) container.ShowSelection(IndexFromContainer(container) == SelectedIndex);
        base.PrepareContainerForItemOverride(element, item);
    }
#endif
}
