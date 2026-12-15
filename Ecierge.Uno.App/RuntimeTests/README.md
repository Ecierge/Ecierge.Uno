# Runtime tests of Ecierge.Uno.App

The tests in this folder run inside the app itself, on the real UI of a head, with the `Uno.UI.RuntimeTests.Engine` package. They are MSTest classes, so Test Explorer lists them once for every target framework of the app, but they are meant to be started with the variables below, which make the app run them after start-up.

## Windows head

The embedded runner of the engine does not work in an unpackaged Windows app, so [WindowsRuntimeTestsRunner](WindowsRuntimeTestsRunner.cs) runs every `[TestMethod]` of the `[TestClass]` types, once for each `[DataRow]`, after the app has started.

```powershell
$env:ECIERGE_RUNTIME_TESTS = '1'
$env:ECIERGE_RUNTIME_TESTS_OUTPUT_PATH = "$PWD\runtime-tests.xml"
dotnet run --project Ecierge.Uno.App -f net10.0-windows10.0.28000
```

The app writes the results as an NUnit 3 file to the output path and exits with code `0` when all tests pass, or `1` when one fails. Without the output path the tests run and only the exit code reports the result.

## Desktop and WebAssembly heads

The runner of the engine starts by itself when `UNO_RUNTIME_TESTS_RUN_TESTS` is set. `true` runs every test, any other value is a filter on the test names. At least one place for the results is required, otherwise the runner does not start.

```powershell
$env:UNO_RUNTIME_TESTS_RUN_TESTS = 'true'
$env:UNO_RUNTIME_TESTS_OUTPUT_PATH = "$PWD\runtime-tests.xml"
dotnet run --project Ecierge.Uno.App -f net10.0-desktop
```

A browser cannot write a file, so on WebAssembly the results go to a URL that you serve. Pass the settings in the address of the page, for example `http://localhost:5000/?UNO_RUNTIME_TESTS_RUN_TESTS=true&UNO_RUNTIME_TESTS_OUTPUT_URL=<url>`, or set `UNO_RUNTIME_TESTS_OUTPUT_URL` as an environment variable of the head.

## Skipped tests

A test that cannot run on a head ends with `Assert.Inconclusive`, and both runners report it as skipped.

## Browser tests

The tests that need a real browser are in the `Ecierge.Uno.App.UITests` project, which drives the WebAssembly head from outside.
