# Ecierge.Uno.Navigation

Region-based navigation for Uno Platform applications, modelled on Uno.Extensions.Navigation. A route is a tree of segments, every region of the user interface (a content control, a navigation view, a selector bar, a dialog) has a navigator, and a navigation shows a route one segment at a time, each segment in the navigator of its own region.

## Routes written as text

A route can be written as text, and the same text is what the address bar of a browser shows and what a link carries.

|Text|Meaning|
|:--|:--|
|`Menu`|The segment `Menu` in the region of the navigator that reads the text|
|`Building/3f2a/Details/Floors`|Segment names, and the value of a data segment (the id of the building) after the segment that owns it|
|`Building/3f2a/!AddAsset`|A dialog, written with the dialog qualifier|
|`/Login`|Starts in the root region|
|`./Info`|Starts in the region inside the content of the navigator|
|`../Menu`|Starts in the region that contains the navigator, one level per `../`|
|`-`|Goes back in the history, one entry per `-`|
|`-/Login`|Navigates, and clears the history once the page is shown, so that the page is its only entry and Back cannot return to what was before; a route that cannot be shown leaves the history as it was|

`Route.ToPath()` writes a route as this text and `NavigatorExtensions.TryParseRoute` reads it, so a route survives a round trip through an address or a link. In a value, `%`, `/`, `?` and a leading `!` are written as `%25`, `%2F`, `%3F` and `%21`.

A segment that has a default nested segment is completed with it, and one whose data the route holds gets its value. A text that lacks the value of a data segment that is mandatory is refused with `MissingRouteDataException`.

## Data segments and the stale data problem

A data segment stands for an entity that the pages below it need, such as a building. A route holds the `NavigationEntity<T>` handle of the entity, not a bare `Task<T>`. All pages below the segment get the same handle, so what one page learns is seen by the others.

- The handle does not load until somebody asks, so reading a route costs no request.
- `GetAsync()` (and a constructor parameter of type `Task<T>`) returns the current attempt, and starts a new one when the last attempt failed or was canceled. A server that was down and came back is therefore not remembered as a failure.
- `ReloadAsync()` loads the entity again and raises `Changed`, so pages that show the entity can read it again.
- A constructor parameter of type `T` is resolved only while the entity is loaded. A parameter of type `NavigationEntity<T>` or `INavigationEntity` gets the handle.
- A data map loads an entity from its value with `LoadEntityAsync(string)`. An entity that lives inside a parent, such as an asset inside a property, is not found by its value alone: the map overrides `LoadEntityAsync(string, INavigationData)`, which gets the data of the route that the handle was made in and reads the value of the parent from the handle of the parent without loading it. The handle keeps that data, so a reload finds the entity too. A handle that was made inside one parent is not reused inside another: when a route names another property, the asset below it gets a handle of its own.

The pages below a data segment are created after the entity has loaded. The page that owns the segment is created at once, so it can show progress, and `INavigationStatus.EntityLoading` tells which load is awaited. If the load fails, the navigation ends with a `NavigationFailedResponse` that carries the exception in `Error`, the requested route and a `Retry` function. A retry shows only what is not shown yet, and the entity loads again.

`INavigationStatus.NavigationFailed` is raised for every failure after `NavigationFinished`. A refusal by the navigation rules is a `NavigationDeniedResponse`, so that the application can send the user to sign in instead of offering a retry.

## History

Every window has one `NavigationJournal`, a list of the whole routes from the root to the page, and a position in it. A navigation of a route adds one entry, however many regions took part in it.

- `HistoryMode.Push` adds an entry, `Replace` takes the place of the current one (for a redirect), `Skip` records nothing and `Reset` clears the history so that the route is its only entry (the text `-/` uses it). A route that is equal to the current entry does not add an entry.
- `GoBackAsync`, `GoForwardAsync` and `GoAsync` show the page of another entry. The shell and the layout that are already right stay, and only the pages that differ change. The position moves after the page was shown, and `IRouteNotifier.RouteChanged` is raised once, after the move.
- When the entry has nothing below a page that shows something below it now, that region is emptied. A navigator of your own empties its region in `TryClearContent`; without it the move fails and the position stays.
- Going back or forward while pages are still opening gives those navigations up: after the entity they wait for has loaded they create no more pages, record nothing, are not announced and answer with `NavigationSupersededResponse`, which is not a failure.
- `NavigationMode` (`New`, `Back`, `Forward`, `Refresh`) tells a page why it is shown.
- The history keeps `NavigationOptions.JournalCapacity` entries.
- An open dialog is an entry of the history by default, so Back closes it. Closing it with its own buttons moves the history back when the page below it is the entry before it, as when the dialog was opened over that page. A dialog that was opened together with its page, in one navigation, has its entry replaced by the page: the position stays and Forward does not open the dialog again. `NavigationOptions.DialogsInHistory = false` keeps the page below the dialog in the history instead. Closing a dialog with its buttons raises `RouteChanged` either way.

In XAML, `NavigateBackAction` and `NavigateForwardAction` go back and forward, and the attached properties `Navigation.CanGoBack` and `Navigation.CanGoForward` of the content of the window can enable a button. A `NavigationView` goes back from its own back button, whichever of `NavigationViewNavigator` and `NavigationViewContentNavigator` serves it; the button is enabled while the journal has an entry to go back to, and the view shows it when its `IsBackButtonVisible` says so.

The `NavigationBar` of Uno Toolkit shows its back arrow in a page that is shown as a dialog, but it goes back through the `Frame` of the page, and a page of this library has none, so the arrow does nothing by itself. Give the bar a `MainCommand` button with `NavigateBackAction`, as `MainPage` of the sample application does: the bar still decides when the button shows, and the action goes back, which closes the dialog.

## Deep links

`DeepLinkMapper.ToRoutePath` turns a link into the text of a route. A link of the custom scheme (`NavigationOptions.DeepLinkScheme`, for example `ecierge-console://Building/3f2a/Assets`) and a link of the web (`https://host/Building/3f2a/Assets`, under `NavigationOptions.BasePath`) name pages. Any other link does not. A link cannot carry the commands of the route text (`-`, `-/`, `/`, `../`, `./`), because it comes from outside. The values of a link are decoded and written again as the route text writes them, so `Building/a%2Fb` opens the building whose value is `a/b`.

- `IDeepLinkSource` gives the link that started the application (`LaunchUri`) and the links that arrive while it runs (`Received`). Windows reads the protocol activation, the desktop reads the command line and the browser reads its address. Other platforms have no source.
- `WindowExtensions.NavigateAsync` puts the page of the launch link into `IPendingNavigation`. When the application has no initial navigation of its own, it opens that page, replacing the first entry of the history. An application with its own initial navigation takes the route with `IPendingNavigation.Consume()`, for example after the user has signed in.
- `Navigator.NavigateToLinkAsync` opens the page of a link at run time. The rules still decide, like for any other navigation.

## Browser history (WebAssembly)

On WebAssembly the history of the browser follows the journal in both directions, and the address bar shows the route under the base path. A value that is `.` or `..` is written as `*.` or `*..` there, because an address drops a segment of dots.

- A page that is added to the journal is added to the history of the browser. The first page takes the place of the entry the page was loaded with.
- Back and Forward of the browser show the page of the entry through the navigators, and the journal follows once the page is shown. A page that cannot be shown returns the browser to the current entry and shows its page again; if that fails too, the history records what is shown. A newer move of the browser does not wait for the page of the older one. Like Back and Forward of the application they give up the navigations under way; when the application moves while a page of a browser move still opens, the browser returns to the current entry first.
- An entry the application did not make, such as the entry of an earlier run after a reload, is opened from its address, and the history of the application starts anew from it, because the browser stands at a position that the entries of the application cannot be measured from any more.
- The state of an entry is the object `{ ecierge: token }`, so it does not clash with the dummy entry that Uno keeps for the back button of the system. The library never makes that button visible on WebAssembly.
- The host of the page has to serve the application for every path. Console does this with the rewrite rule of its static web app.

## Back button of the system

On Android and iOS the back button of the system goes back in the journal while there is an entry to go back to, and leaves the application otherwise. `NavigationOptions.UseNativeBackButton` turns it on or off explicitly. It is never used on WebAssembly.

## Options

|Option|Default|Meaning|
|:--|:--|:--|
|`DialogsInHistory`|`true`|An open dialog is an entry of the history|
|`DialogCloseButtonText`|`Close`|The close button of a dialog that is built around a view that is not a content dialog; without a text the dialog has no button|
|`DialogBorderThickness`|`1`|The outline of such a dialog, in the outline color of the theme (Material `OutlineBrush`, Fluent `CardStrokeColorDefaultBrush`); `0` leaves the dialog as the theme draws it|
|`JournalCapacity`|`100`|The number of entries the history keeps|
|`StaleNavigationTimeout`|`30` seconds|A navigation that has been open for longer is left out by the navigations that start after it, so that one that never ends does not hold back the history and the announcements for ever|
|`AddressBarUpdateEnabled`|`true`|The browser history follows the journal (WebAssembly)|
|`UseNativeBackButton`|`true` on Android and iOS|The back button of the system goes back in the journal|
|`DeepLinkScheme`|none|The scheme of the links that open a page, such as `ecierge-console`|
|`BasePath`|`/`|The path under which the application is hosted on the web|

The options are bound from the `NavigationOptions` section of the configuration, and the callback of `AddNavigation` adjusts them after that.

## Breadcrumbs

`NavigationBreadcrumbBar` (namespace `Ecierge.Uno.Navigation.Controls`) shows the route of the window in a WinUI `BreadcrumbBar`, from the root down to the page. Put one bar into the shell or into the layout of a group of pages; it follows the root navigator of the window, also from outside the navigation regions.

```xml
<navc:NavigationBreadcrumbBar xmlns:navc="using:Ecierge.Uno.Navigation.Controls" Padding="16,8,16,0" />
```

- A named segment is a breadcrumb with its `Title`, else with its name. The title is first looked up as the key of a resource of the `IStringLocalizer` of the application (`UseLocalization`); a missing or empty resource leaves the title as it is written.
- A segment that owns a data segment is one breadcrumb together with its value. It shows the name that the data map gives for the loaded entity (`NavigationDataMap<T>.GetDisplayName`), and the title of the segment while the entity loads the first time or when its load failed. While the entity loads again the breadcrumb keeps the last name.
- A dialog is not a breadcrumb: the breadcrumbs stand for the page under it.
- A segment with `HidesBreadcrumbBar` hides the bar while the route passes through it, for example a page that shows a web site. Space around the bar is given with `Padding`, which collapses with it.
- A segment with `HidesBreadcrumb` is left out of the breadcrumbs and the bar shows the other levels, for example the default page of a level that needs no breadcrumb of its own. A segment that owns a data segment is left out together with its value, and the breadcrumbs after it still lead through it. When the segments below the last level that is shown are left out, that level stands for the page that is shown.
- A click on a breadcrumb opens its level with its default pages and adds an entry to the history. A default page that needs data gets the value that the page shown has for it. A click on the last breadcrumb, or on a level whose default page is the page that is shown, asks the page to load its data again; a level that has no default page, or whose default page needs a value that the page shown does not have, opens nothing. The WinUI bar shows the last breadcrumb as text, not as a button, so the control catches a tap on it itself.

```csharp
new NameSegment("Building", views[typeof(BuildingShell)], new DataSegment("BuildingInfo", data[typeof(BuildingInfo)], true,
    new NameSegment("Assets", views[typeof(AssetsPage)]) { Title = "Assets" },
    new NameSegment("Overview", views[typeof(OverviewPage)], isDefault: true) { HidesBreadcrumb = true },
    new NameSegment("Web", views[typeof(WebPage)]) { HidesBreadcrumbBar = true }))
{
    Title = "Building"
};

public override string? GetDisplayName(BuildingInfo entity) => entity.Name;
```

A page loads its data again when the page itself or its view model implements `IRefreshable`, a `RefreshCommand` that the bar runs if it can execute. The page decides what that means: a list keeps its filter, an editor with changes that are not saved asks first. `Navigator.TryRefreshPage()` runs the command of the innermost such page below a navigator, outside a dialog. The library never creates a page again.

When segments of the same name are registered by several modules, the merged segment keeps the title that one registration has; two different titles are refused, and one registration that hides the bar or the breadcrumb of the segment hides it for the merged segment.

## Tests

`Ecierge.Uno.Navigation.Tests` runs on plain `net10.0` with MSTest on Microsoft.Testing.Platform. It needs no user interface: a fake navigator stands for the control of a region and an immediate dispatcher stands for the thread of the user interface.

```powershell
dotnet build Ecierge.Uno.Navigation.Tests
./Ecierge.Uno.Navigation.Tests/bin/Debug/net10.0/Ecierge.Uno.Navigation.Tests.exe
```

## Known limits

- `NavigationViewContentNavigator` and `SelectorBarNavigator` skip a navigation to the segment that is already shown, also when the value of its data segment differs. A page that was created from an older load refreshes through `IRefreshable` (the last breadcrumb runs it), or takes `NavigationEntity<T>` and listens to `Changed`.
- A link that reaches an application that is already running is not handed to it on Windows and on the desktop, where the system starts another process with the link.
- A dialog is a step of the route, but the entries of the browser before the first page of a session cannot be removed, so Back of the browser can leave the application.
- Navigation guards (a confirmation before the user leaves a page with unsaved changes) are not part of the library yet.
- A navigation that shows a view waits until the view is loaded, so that the regions inside it exist before the rest of the route is navigated, but at most `VisualTreeTimeout` (5 seconds, a protected virtual property of `FactoryNavigator<T>`). When the view is still not loaded then, for example a dialog that the platform could not show, the navigation logs a warning and fails, so the segments below the view are not shown in its place. The view is removed from its region, and a dialog that could not be shown is closed, so repeating the navigation shows it again. A newer navigation that has taken the region over meanwhile keeps what it shows. The history and the announcements of the routes that start while a navigation is open wait for it, so a slow navigation delays them, for at most `StaleNavigationTimeout`: a navigation that starts after that time leaves it out, and a navigation that was left out is recorded and announced when it ends, if no other navigation is open then and the user did not go back or forward meanwhile.
