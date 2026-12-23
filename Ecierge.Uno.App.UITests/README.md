# Ecierge.Uno.App.UITests

Browser tests of the WebAssembly head of the sample app, written with [Playwright](https://playwright.dev/dotnet/) and MSTest. They replaced `Uno.UITest` and Selenium, which start the browser through `wmic.exe`, and Windows 11 24H2 and newer do not have it.

## Run the tests

The tests do not start the app, so serve its WebAssembly head first, then run the tests from Test Explorer or from the command line.

```powershell
$env:ASPNETCORE_URLS = 'http://localhost:5000'
dotnet run --project Ecierge.Uno.App -f net10.0-browserwasm --no-launch-profile
```

```powershell
dotnet test Ecierge.Uno.App.UITests
```

Serve a `Debug` build, which `dotnet run` makes by default, or add `-p:IsUiAutomationMappingEnabled=True` to a `Release` one. Without the mapping Uno writes no `xamlautomationid` attributes, and the tests find no element.

## Settings

Environment variables override the defaults of [Constants.cs](Constants.cs).

|Variable|Default|Meaning|
|---|---|---|
|`ECIERGE_UITESTS_BASE_URI`|`http://localhost:5000/`|The address of the WebAssembly head.|
|`ECIERGE_UITESTS_BROWSER_CHANNEL`|`msedge`|The installed browser to drive, `chrome` on a machine without Edge. No browser is downloaded.|
|`ECIERGE_UITESTS_HEADED`|not set|`1` or `true` shows the browser window.|

## Write a test

Derive from `TestBase`. Every test gets its own browser context and a page that has loaded the app. Find an element by the `AutomationProperties.AutomationId` it has in XAML with `ByAutomationId`, because Uno renders it as the `xamlautomationid` attribute of the DOM element. Playwright waits for an element before it acts on it, so do not add fixed delays.
