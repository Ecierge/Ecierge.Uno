namespace Ecierge.Uno.App.UITests;

using System;

/// <summary>
/// Settings of the browser tests. Every value can be overridden with an environment variable, so that the same tests run on a developer machine and on a build agent.
/// </summary>
public static class Constants
{
    /// <summary>
    /// The address of the WebAssembly head of the app, which must be running before the tests start.
    /// <c>dotnet run --project Ecierge.Uno.App -f net10.0-browserwasm --no-launch-profile</c> with <c>ASPNETCORE_URLS</c> set to this address serves it.
    /// </summary>
    public static readonly Uri WebAssemblyDefaultUri = new(Environment.GetEnvironmentVariable("ECIERGE_UITESTS_BASE_URI") ?? "http://localhost:5000/");

    /// <summary>
    /// The installed browser that Playwright drives, so that no browser has to be downloaded. Edge is the browser of this solution, see <c>.github/copilot-instructions.md</c>. Use <c>chrome</c> on a machine without Edge.
    /// </summary>
    public static readonly string BrowserChannel = Environment.GetEnvironmentVariable("ECIERGE_UITESTS_BROWSER_CHANNEL") ?? "msedge";

    /// <summary>
    /// Shows the browser window when <c>ECIERGE_UITESTS_HEADED</c> is <c>1</c> or <c>true</c>, to watch a test or to debug it.
    /// </summary>
    public static readonly bool IsHeaded = Environment.GetEnvironmentVariable("ECIERGE_UITESTS_HEADED") is "1" or "true";

    /// <summary>
    /// How long the app may need to start. The first load of a WebAssembly app downloads the runtime and the assemblies.
    /// </summary>
    public static readonly TimeSpan AppLoadTimeout = TimeSpan.FromMinutes(1);
}
