namespace Ecierge.Uno.App.UITests;

using System;
using System.IO;
using System.Threading.Tasks;

using Microsoft.Playwright;

/// <summary>
/// Opens the app in a fresh browser context for every test, so that no test depends on the state that another one left.
/// </summary>
[TestClass]
public abstract class TestBase
{
    private IBrowserContext? context;

    /// <summary>
    /// The context of the running test. MSTest sets it before every test.
    /// </summary>
    public TestContext TestContext { get; set; } = null!;

    /// <summary>
    /// The page that shows the app.
    /// </summary>
    protected IPage Page { get; private set; } = null!;

    [TestInitialize]
    public async Task SetUpTest()
    {
        var browser = await BrowserHost.GetBrowserAsync();
        context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            // The page of the sample is taller than the default viewport, a larger one keeps the controls under test on the screen
            ViewportSize = new ViewportSize { Width = 1280, Height = 1200 },
        });
        Page = await context.NewPageAsync();
        Page.SetDefaultTimeout((float)Constants.AppLoadTimeout.TotalMilliseconds);

        try
        {
            // The whole address, not a path under it: a head that is served under a sub path keeps that path
            await Page.GotoAsync(Constants.WebAssemblyDefaultUri.AbsoluteUri);
        }
        catch (PlaywrightException ex) when (ex.Message.Contains("ERR_CONNECTION_REFUSED", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Nothing listens on {Constants.WebAssemblyDefaultUri}. Start the WebAssembly head first: dotnet run --project Ecierge.Uno.App -f net10.0-browserwasm --no-launch-profile, with ASPNETCORE_URLS set to that address.",
                ex);
        }
    }

    [TestCleanup]
    public async Task TearDownTest()
    {
        if (context is null)
        {
            return;
        }

        try
        {
            // The page does not exist when the set up failed before it was created, and the screenshot would hide that failure
            if (Page is not null)
            {
                await TakeScreenshotAsync("teardown");
            }
        }
        finally
        {
            await context.CloseAsync();
            context = null;
        }
    }

    /// <summary>
    /// Finds an element by its <c>AutomationProperties.AutomationId</c>, which Uno renders as the <c>xamlautomationid</c> attribute of the DOM element on WebAssembly.
    /// </summary>
    protected ILocator ByAutomationId(string automationId) => Page.Locator($"[xamlautomationid='{automationId}']");

    /// <summary>
    /// Saves a screenshot of the page and adds it to the results of the test.
    /// </summary>
    protected async Task<FileInfo> TakeScreenshotAsync(string stepName)
    {
        var title = $"{TestContext.TestName}_{stepName}".Replace(" ", "_").Replace(".", "_");
        var directory = TestContext.TestResultsDirectory ?? Path.GetTempPath();
        var path = Path.Combine(directory, title + ".png");

        await Page.ScreenshotAsync(new PageScreenshotOptions { Path = path });
        TestContext.AddResultFile(path);

        return new FileInfo(path);
    }
}
