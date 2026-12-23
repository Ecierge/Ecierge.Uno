namespace Ecierge.Uno.App.UITests;

using System.Threading;
using System.Threading.Tasks;

using Microsoft.Playwright;

/// <summary>
/// Starts one browser for the whole test run and closes it at the end. A browser process is slow to start, a context of it is not, so every test gets its own context instead.
/// </summary>
[TestClass]
public static class BrowserHost
{
    private static readonly SemaphoreSlim gate = new(1, 1);
    private static IPlaywright? playwright;
    private static IBrowser? browser;

    /// <summary>
    /// Gets the browser of the run and starts it on the first call.
    /// </summary>
    public static async Task<IBrowser> GetBrowserAsync()
    {
        await gate.WaitAsync();
        try
        {
            if (browser is null)
            {
                var created = await Playwright.CreateAsync();
                try
                {
                    browser = await created.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
                    {
                        Channel = Constants.BrowserChannel,
                        Headless = !Constants.IsHeaded,
                    });
                }
                catch
                {
                    // Every test would start another instance while the browser cannot be launched
                    created.Dispose();
                    throw;
                }

                playwright = created;
            }

            return browser;
        }
        finally
        {
            gate.Release();
        }
    }

    [AssemblyCleanup]
    public static async Task CloseAsync()
    {
        if (browser is not null)
        {
            await browser.CloseAsync();
            browser = null;
        }

        playwright?.Dispose();
        playwright = null;
    }
}
