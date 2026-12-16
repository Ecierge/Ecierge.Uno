# Runtime tests of Ecierge.Uno.App

The tests in this folder run inside the app itself, on the real UI of a head, with the `Uno.UI.RuntimeTests.Engine` package. They are MSTest classes, so Test Explorer lists them once for every target framework of the app, but they are meant to be started with the settings below, which make the app run them after start-up.

Run the commands below from the root of the repository. The launch profiles put the result files next to the project with `$(ProjectDir)`, which `dotnet run` expands only with the .NET 11 SDK. The .NET 10 SDK takes it as a part of the file name.

## Windows head

The embedded runner of the engine does not work in an unpackaged Windows app, so [WindowsRuntimeTestsRunner](WindowsRuntimeTestsRunner.cs) runs every `[TestMethod]` of the `[TestClass]` types after the app has started.

The launch profile `Ecierge.Uno.App (Runtime tests, WinAppSDK Unpackaged)` sets `ECIERGE_RUNTIME_TESTS` and `ECIERGE_RUNTIME_TESTS_OUTPUT_PATH`:

```powershell
dotnet run --project Ecierge.Uno.App -f net10.0-windows10.0.28000 -p:Platform=x64 -p:WindowsPackageType=None --launch-profile "Ecierge.Uno.App (Runtime tests, WinAppSDK Unpackaged)"
```

Both properties are required. The Windows App SDK needs an architecture, and without `WindowsPackageType=None` `dotnet run` starts the packaged app, which does not get the environment variables and so does not run the tests.

The app writes the results as an NUnit 3 file to `Ecierge.Uno.App/nunit-runtime-tests-windows.xml` and exits with code `0` when all tests pass, or `1` when one fails. Without the output path the tests run and only the exit code reports the result.

## Desktop and WebAssembly heads

The runner of the engine starts by itself when `UNO_RUNTIME_TESTS_RUN_TESTS` is set. `true` runs every test, any other value is a filter on the test names. At least one place for the results is required, otherwise the runner does not start.

The launch profile `Ecierge.Uno.App (Runtime tests, Desktop)` runs every test and writes the results to `Ecierge.Uno.App/nunit-runtime-tests-desktop.xml`:

```powershell
dotnet run --project Ecierge.Uno.App -f net10.0-desktop --launch-profile "Ecierge.Uno.App (Runtime tests, Desktop)"
```

To run only some of the tests, set the variables yourself and do not use a launch profile:

```powershell
$env:UNO_RUNTIME_TESTS_RUN_TESTS = 'Replacing_the_template'
$env:UNO_RUNTIME_TESTS_OUTPUT_PATH = "$PWD\runtime-tests.xml"
dotnet run --project Ecierge.Uno.App -f net10.0-desktop --no-launch-profile
```

The launch profile `Ecierge.Uno.App (Runtime tests, WebAssembly)` opens the browser at an address that runs every test, and the results stay on the page. `dotnet run` does not open a browser, so start this profile from the IDE or open its `launchUrl` yourself.

A browser cannot write a file for you, so to keep the results of the WebAssembly head send them to a URL that you serve. It must accept a `POST` request and store its body. Pass the settings in the address of the page, for example `http://localhost:5000/?UNO_RUNTIME_TESTS_RUN_TESTS=true&UNO_RUNTIME_TESTS_OUTPUT_URL=<url>`, where `<url>` is URL-encoded, or set `UNO_RUNTIME_TESTS_OUTPUT_URL` as an environment variable of the head.

## Skipped tests

A test that cannot run on a head ends with `Assert.Inconclusive`, and both runners report it as skipped.

## Browser tests

The tests that need a real browser are in the `Ecierge.Uno.App.UITests` project, which drives the WebAssembly head from outside.
