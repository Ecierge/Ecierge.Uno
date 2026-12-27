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
|`-/Login`|Navigates, and clears the history once the page is shown, so that the page is its only entry and Back cannot return to what was before; a route that cannot be shown leaves the history as it was. A bare `-/` shows nothing and only clears the history|

`Route.ToPath()` writes a route as this text and `NavigatorExtensions.TryParseRoute` reads it, so a route survives a round trip through an address or a link. In a value, `%`, `/`, `?` and a leading `!` are written as `%25`, `%2F`, `%3F` and `%21`, so a part of the text that starts with `!` is always a dialog.

A segment that has a default nested segment is completed with it, and one whose data the route holds gets its value, also when a dialog follows it: `Building/!AddAsset` takes the building from the data. A text that lacks the value of a data segment that is mandatory is refused with `MissingRouteDataException`. A data segment without a data map has text as its value, and the pages find the text in the data of the route. A value cannot be empty: the text of a route has no way to write it, so a route with an empty value is refused with `InvalidOperationException`.

## Data segments and the stale data problem

A data segment stands for an entity that the pages below it need, such as a building. A route holds the `NavigationEntity<T>` handle of the entity, not a bare `Task<T>`. All pages below the segment get the same handle, so what one page learns is seen by the others.

- The handle does not load until somebody asks, so reading a route costs no request.
- `GetAsync()` (and a constructor parameter of type `Task<T>`) returns the current attempt, and starts a new one when the last attempt failed or was canceled. A server that was down and came back is therefore not remembered as a failure.
- `ReloadAsync()` loads the entity again and raises `Changed`, so pages that show the entity can read it again.
- A constructor parameter of type `T` is resolved only while the entity is loaded. A parameter of type `NavigationEntity<T>` or `INavigationEntity` gets the handle.
- A data map loads an entity from its value with `LoadEntityAsync(string)`. An entity that lives inside a parent, such as an asset inside a property, is not found by its value alone: the map overrides `LoadEntityAsync(string, INavigationData)`, which gets the data of the route that the handle was made in and reads the value of the parent from the handle of the parent without loading it. The handle keeps that data, so a reload finds the entity too. A handle that was made inside one parent is not reused inside another: when a route names another property, the asset below it gets a handle of its own. So does a segment whose data holds another value under a key that no segment is named after, such as a tenant, because the map may read it.

The pages below a data segment are created after the entity has loaded. The page that owns the segment is created at once, so it can show progress, and `INavigationStatus.EntityLoading` tells which load is awaited. If the load fails, the navigation ends with a `NavigationFailedResponse` that carries the exception in `Error`, the requested route and a `Retry` function. A retry shows only what is not shown yet, and the entity loads again. A `ReloadAsync()` while a navigation waits for the entity replaces the awaited attempt: the navigation goes on with the new one, and does not wait for the old one, which may never end.

`INavigationStatus.NavigationFailed` is raised for every failure after `NavigationFinished`. A refusal by the navigation rules is a `NavigationDeniedResponse`, so that the application can send the user to sign in instead of offering a retry. A navigation to a whole route (`NavigateToAsync`, and going back and forward) asks the rules about the whole route before anything changes, also when only its last page changes. One that only closes dialogs asks nothing, as the page below them is shown already. A dialog that is requested through a navigator above the page that is shown, such as the root, is for whatever is shown: when the rules allow it and another page or value is shown there meanwhile, they are asked again about the dialog with the data of that page. A refusal ends the request.

## History

Every window has one `NavigationJournal`, a list of the whole routes from the root to the page, and a position in it. A navigation of a route adds one entry, however many regions took part in it.

- `HistoryMode.Push` adds an entry, `Replace` takes the place of the current one (for a redirect), `Skip` records nothing and `Reset` clears the history so that the route is its only entry (the text `-/` uses it). A route that is equal to the current entry does not add an entry.
- A navigation that fails or is refused after its first pages were shown leaves them on the screen, and the history gets them, so the current entry is always the page that the user sees. A retry that succeeds takes the place of that entry. A `Reset` that ends this way adds the entry and does not clear the history.
- `GoBackAsync`, `GoForwardAsync` and `GoAsync` show the page of another entry. The shell and the layout that are already right stay, and only the pages that differ change. The position moves after the page was shown, also when only the first pages of the entry could be shown, and `IRouteNotifier.RouteChanged` is raised once, after the move. A move that starts while another one is under way is counted from the entry that the other one goes to, so two quick clicks on Back go back by two entries.
- When the entry has nothing below a page that shows something below it now, that region is emptied, also when the entry goes on with a dialog over that page and when a selector has just shown the page again with what it showed before. A dialog that such a page opened while it was hidden is closed, unless the entry has it. So is the dialog of a hidden page when the page around the selector is replaced. A navigator of your own empties its region in `TryClearContent`; without it the move fails and the position stays. A navigator that derives from `FactoryNavigator<T>` has to implement it.
- Going back or forward while pages are still opening gives those navigations up: they stop waiting for an entity or for a view to load, create no more pages, record nothing, are not announced and answer with `NavigationSupersededResponse`, which is not a failure. A navigation that waits for the region inside its page answers with it too when a newer navigation replaces the page or empties its region, and also when it shows the page again at the same route with a view of its own, which is another page. A page that gets another value is another page too, also when it gets the value before back later. So does a navigation whose page a newer navigation replaced before it ended, also when that is the page that it was started from (the page around the region that it was started in, the page that a dialog is requested over, the page that asks for the dialog while it is created or the page that a move keeps), and it creates no more pages and opens no dialog over the newer page. The pages around that one count too when the navigation was started on the screen: a selector that has shown another item and then the one of the navigation again has left the page of the navigation, although the item gets back the region that it had. A navigation that is started in a page that is hidden or covered by a dialog goes on in that page, also when a selector shows or hides the page meanwhile, until another page or another value takes the place of the page or of a page around it; whether it was started on the screen is read when the navigation starts, so a page that a selector hides while the start is announced is left.
- `NavigationMode` (`New`, `Back`, `Forward`, `Refresh`) tells a page why it is shown.
- The history keeps `NavigationOptions.JournalCapacity` entries.
- An open dialog is an entry of the history by default, and the entry before it is the page below it. It makes no difference whether the dialog was opened over the page or one navigation opened both: `Second/!Edit` is recorded as `Second` and then `Second/!Edit`. Back closes the dialog, closing it with its own buttons moves the history back to the page, and Forward opens it again, with what the caller gave for it. Only one dialog is open at a time: a route that starts with a dialog closes the one that is open, also when it is requested from inside that dialog, and takes its place over the page and in the history. `NavigationOptions.DialogsInHistory = false` keeps only the page below the dialog in the history. Closing a dialog with its buttons raises `RouteChanged` either way. A navigation that replaces the page below a dialog, also a route such as `/Login`, closes the dialog first; a selector that shows the selected item again keeps it, unless the page gets another value or the route goes on with another dialog or with a page in the region under the dialog. A navigation that closes a dialog waits until it is closed: a `ContentDialog` whose `Closing` is canceled, also after a deferral, stays open, the navigation fails and the position in the history stays. A handler that cancels the closing only while it decides, and takes that back before it completes its deferral, is waited for on Windows; Uno does not tell when a closing is decided, so on the other platforms the cancellation counts at once. A dialog navigator of your own says that in `TryCloseDialogAsync`. A page can open a dialog while it is created, as a view model does in its constructor: the dialog is over that page, gets its data and comes after it in the history, and is closed when the page cannot be created.

In XAML, `NavigateBackAction` and `NavigateForwardAction` go back and forward, and the attached properties `Navigation.CanGoBack` and `Navigation.CanGoForward` of the content of the window can enable a button. A `NavigationView` goes back from its own back button, whichever of `NavigationViewNavigator` and `NavigationViewContentNavigator` serves it; the button is enabled while the journal has an entry to go back to, and the view shows it when its `IsBackButtonVisible` says so.

The `NavigationBar` of Uno Toolkit shows its back arrow in a page that is shown as a dialog, but it goes back through the `Frame` of the page, and a page of this library has none, so the arrow does nothing by itself. Give the bar a `MainCommand` button with `NavigateBackAction`, as `MainPage` of the sample application does: the bar still decides when the button shows, and the action goes back, which closes the dialog.

## Deep links

`DeepLinkMapper.ToRoutePath` turns a link into the text of a route. A link of the custom scheme (`NavigationOptions.DeepLinkScheme`, for example `ecierge-console://Building/3f2a/Assets`) and a link of the web (`https://host/Building/3f2a/Assets`, under `NavigationOptions.BasePath`) name pages. Any other link does not. A link of the custom scheme with a user before its first segment, as in `ecierge-console://user:password@Building`, names no page either, so that the reason of a failure never holds the password. A link cannot carry the commands of the route text (`-`, `-/`, `/`, `../`, `./`), because it comes from outside. The values of a link are decoded and written again as the route text writes them, so `Building/a%2Fb` opens the building whose value is `a/b`. A link writes `!` as the route text does: a segment that starts with `!` is a dialog, and a value that starts with `!` has it escaped, so `Building/%21x` opens the building whose value is `!x`.

- `IDeepLinkSource` gives the link that started the application (`LaunchUri`) and the links that arrive while it runs (`Received`). Windows reads the protocol activation and, when there is none, as for an application that is not packaged, the command line; the desktop reads the command line and the browser reads its address. Other platforms have no source.
- `WindowExtensions.NavigateAsync` puts the page of the launch link into `IPendingNavigation`. When the application has no initial navigation of its own, it opens that page, replacing the first entry of the history. When the link names no page or its page cannot be shown, the default page opens instead as the only entry of the history and the reason is logged; only a dialog of the link that refuses to close keeps the page under it. A link that names only a dialog opens it over the default page. An application with its own initial navigation takes the route with `IPendingNavigation.Consume()`, for example after the user has signed in.
- A link that arrives while the application runs is opened by one window: the one that was connected first among those that are open. An application that needs another window, for example the one that shows the building of the link, registers its own `IDeepLinkTargetSelector`, which gets the link and the root navigators of the open windows and gives the ones that open the link – one, several or none. The source may raise the link on any thread, and the window opens it on its own thread. Like any other navigation, the link adds an entry to the history, so the user can go back to the page that it left. A link that cannot be opened is logged and adds no entry to the history. The log and the reason of the failure name a link without its user, query and fragment, which can hold a secret such as the code of a sign-in. What its navigation has shown stays, as after any other navigation that fails: when the building of a link cannot be loaded, the page of that building stays on the screen, and `INavigationStatus.NavigationFailed` gives the error and the retry. The default page opens only for the link that started the application, and not when going back or forward gave that link up, because what the user went to stays.
- `Navigator.NavigateToLinkAsync` opens the page of a link at run time. The rules still decide, like for any other navigation. A link whose page or dialog cannot be shown gives a `NavigationFailedResponse` with the exception in `Error`, also when a view or a data map throws, so opening a link needs no handler of exceptions.

## Browser history (WebAssembly)

On WebAssembly the history of the browser follows the journal in both directions, and the address bar shows the route under the base path. A value that is `.` or `..` is written as `*.` or `*..` there, because an address drops a segment of dots.

- A page that is added to the journal is added to the history of the browser. The first page takes the place of the entry the page was loaded with. An application that starts at the address of a dialog gets two entries: the page below the dialog takes the place of that entry, and the dialog is added after it, so Back closes the dialog instead of leaving the application.
- Back and Forward of the browser show the page of the entry through the navigators, and the journal follows once the page is shown. A page that cannot be shown returns the browser to the current entry and shows its page again, unless nothing has changed, so that a dialog over it stays; if that fails too, the history records what is shown. A newer move of the browser does not wait for the page of the older one. Like Back and Forward of the application they give up the navigations under way. When the application moves or opens another page while a page of a browser move still opens, the page of the application stays: the browser returns to the current entry first, or, from an entry that the application did not make, the history starts anew with the current page in the place of that entry.
- When only the first pages of a route could be shown, the address bar keeps the address of the whole route, so a reload asks for it again. The page takes the place of that entry when it is opened later, by the retry or by the user.
- An entry the application did not make, such as the entry of an earlier run after a reload, is opened from its address, and the history of the application starts anew from it, because the browser stands at a position that the entries of the application cannot be measured from any more. The same happens in the rare case that the user moves in the browser before it got a page that the application has just shown.
- The state of an entry is the object `{ ecierge: token }`, so it does not clash with the dummy entry that Uno keeps for the back button of the system. The library never makes that button visible on WebAssembly.
- The host of the page has to serve the application for every path. Console does this with the rewrite rule of its static web app.

## Back button of the system

On Android and iOS the back button of the system goes back in the journal while there is an entry to go back to, and leaves the application otherwise. `NavigationOptions.UseNativeBackButton` turns it on or off explicitly. It is never used on WebAssembly.

An open `ContentDialog` takes the back button of the system before the navigation does: Uno closes it the way its close button does, as every Android application closes a dialog first. The history then moves as it does for a dialog that is closed with its own buttons: back to the page below the dialog, also from the second page inside the dialog. With `DialogsInHistory = false` the back button only closes the dialog and does not go to the page before it.

## Options

|Option|Default|Meaning|
|:--|:--|:--|
|`DialogsInHistory`|`true`|An open dialog is an entry of the history|
|`DialogCloseButtonText`|`Close`|The close button of a dialog that is built around a view that is not a content dialog; without a text the dialog has no button|
|`DialogDefaultButton`|`None`|The button that Enter presses in such a dialog; with `None` Enter in a text box does not close the dialog, with `Close` it does|
|`DialogBorderThickness`|`1`|The outline of such a dialog, in the outline color of the theme (Material `OutlineBrush`, Fluent `CardStrokeColorDefaultBrush`); `0` leaves the dialog as the theme draws it|
|`JournalCapacity`|`100`|The number of entries the history keeps|
|`StaleNavigationTimeout`|`30` seconds|A navigation that has been open for longer is left out by the navigations that start after it, so that one that never ends does not hold back the history and the announcements for ever|
|`RegionTimeout`|`5` seconds|How long a navigation waits for the region inside a page when its route goes on below the page|
|`AddressBarUpdateEnabled`|`true`|The browser history follows the journal (WebAssembly)|
|`UseNativeBackButton`|`true` on Android and iOS|The back button of the system goes back in the journal|
|`DeepLinkScheme`|none|The scheme of the links that open a page, such as `ecierge-console`|
|`BasePath`|`/`|The path under which the application is hosted on the web|

The options are bound from the `NavigationOptions` section of the configuration, and the callback of `AddNavigation` adjusts them after that.

## Breadcrumbs

`NavigationBreadcrumbBar` (namespace `Ecierge.Uno.Navigation.Controls`) shows the route of the window in a WinUI `BreadcrumbBar`, from the root down to the page. Put one bar into the shell or into the layout of a group of pages; it follows the root navigator of the window, also from outside the navigation regions.

```xml
<navc:NavigationBreadcrumbBar xmlns:navc="using:Ecierge.Uno.Navigation.Controls" Padding="16,8" />
```

- A named segment is a breadcrumb with its `Title`, else with its name. The title is first looked up as the key of a resource of the `IStringLocalizer` of the application (`UseLocalization`); a missing or empty resource leaves the title as it is written.
- A segment that owns a data segment is one breadcrumb together with its value. It shows the name that the data map gives for the loaded entity (`NavigationDataMap<T>.GetDisplayName`), and the title of the segment while the entity loads the first time or when its load failed. While the entity loads again the breadcrumb keeps the last name.
- A dialog is not a breadcrumb: the breadcrumbs stand for the page under it.
- `NameSegment.Breadcrumb` tells what a segment does to the breadcrumbs. `Visible` is the default. `Hidden` leaves the segment out and the bar shows the other levels, for example for the default page of a level that needs no breadcrumb of its own; a segment that owns a data segment is left out together with its value, and the breadcrumbs after it still lead through it. `BarHidden` hides the bar while the route passes through the segment, for example for a page that shows a web site. Space around the bar is given with `Padding`, which collapses with it.
- A click on a breadcrumb opens its level with its default pages and adds an entry to the history. A default page that needs data gets the value that the page shown has for it. A level opens nothing when it has no default page, or when its default page needs a value that the page shown does not have.
- A click on the last breadcrumb, or on a level whose default page is the page that is shown, asks the page to load its data again (see below). The `BreadcrumbBar` of WinUI shows its last item as text; the bar of this library has a style of its own for the items, in which the last one is a button too.

```csharp
new NameSegment("Building", views[typeof(BuildingShell)],
new DataSegment("BuildingInfo", data[typeof(BuildingInfo)], true,
    new NameSegment("Assets", views[typeof(AssetsPage)]) { Title = "Assets" },
    new NameSegment("Overview", views[typeof(OverviewPage)], isDefault: true) { Breadcrumb = BreadcrumbVisibility.Hidden },
    new NameSegment("Web", views[typeof(WebPage)]) { Breadcrumb = BreadcrumbVisibility.BarHidden })
)
{
    Title = "Building"
};

public override string? GetDisplayName(BuildingInfo entity) => entity.Name;
```

A page loads its data again when the page itself or its view model implements `IRefreshable`, which gives the `RefreshCommand` that the bar runs if it can execute. The page decides what that means: a list keeps its filter, an editor with changes that are not saved asks first. `Navigator.TryRefreshPage()` runs the command of the innermost such page below a navigator, outside a dialog, for example from a keyboard accelerator. The library never creates a page again.

When segments of the same name are registered by several modules, the merged segment keeps the title that one registration has and the permissions of all of them, is the default segment when one registration is, and has the greater `BreadcrumbVisibility`: one registration that hides the breadcrumb or the bar hides it for the merged segment. Two different titles or views, two dialogs of one name, and two data segments that differ in the name, in the data map or in whether the value is mandatory are refused when the registry is built. The segments nested in it, also those in its data segment, are merged by the same rules on every level.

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
- A navigation that shows a page waits for the region inside the page when the route goes on below it. The page attaches the region when it is laid out, and the page of an item of a selector (`SelectorBar`, `NavigationView`) is laid out only after the item was selected. A page that has attached no region in `RegionTimeout` fails the navigation, so a route below a page that has no region at all ends with an error after that time. A selector shows and hides the pages of its items, so it remembers the region of every page and uses it again when the page is shown again; what the page showed below itself stays in the route, unless a move to a whole route ends above it or opens a dialog over the page. The selection of an item names no value, so a page with a value that the user selects again stays at the value that it was shown for, also when the selector was loaded again meanwhile. What handles the selection in the application, such as a handler of `SelectionChanged`, can navigate on, to another item or to a page below the selected one: the navigation that selected the item is given up then. A region that a page attaches while a dialog is open over the page does not take the place of the dialog: it follows the page in the route once the dialog is closed, with what it shows then. What the page showed for another value of the item (for example `Report/1/Details` when `Report/2` is shown) does not stay, also when the item stays selected: the region is emptied before the page gets the value, and a region that cannot be emptied fails the navigation, so the page keeps the value that its region has. A dialog that is open over the page or its region is closed first, also when the region shows no page yet, so that it does not stay over a page that it was not opened for, and a dialog that does not close fails the navigation too.
- A navigation that shows a view waits until the view is loaded, so that the regions inside it exist before the rest of the route is navigated, but at most `VisualTreeTimeout` (5 seconds, a protected virtual property of `FactoryNavigator<T>`). When the view is still not loaded then, for example a dialog that the platform could not show, the navigation logs a warning and fails, so the segments below the view are not shown in its place. The view is removed from its region by `TryClearContent`, and a dialog that could not be shown is closed, so repeating the navigation shows it again. A region that cannot remove the view goes on showing it, with its route and the entities of its page. A navigation that has taken the region over meanwhile keeps what it shows, also an older one whose view was created later. The navigation whose view was not loaded is then given up with `NavigationSupersededResponse` instead of failing, as it is when the region was emptied meanwhile. The history and the announcements of the routes that start while a navigation is open wait for it, so a slow navigation delays them, for at most `StaleNavigationTimeout`: a navigation that starts after that time leaves it out, and a navigation that was left out is recorded and announced when it ends, if no other navigation is open then and the user did not go back or forward meanwhile.
