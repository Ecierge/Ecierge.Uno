namespace Ecierge.Uno.App.UITests;

using System.Threading.Tasks;

[TestClass]
public class Given_MainPage : TestBase
{
    [TestMethod]
    public async Task When_SmokeTest()
    {
        // Playwright waits until the button exists, is visible and no splash screen covers it, so no fixed delay is needed
        var button = ByAutomationId("SecondPageButton");
        await button.ClickAsync();

        // Take a screenshot and add it to the test results
        await TakeScreenshotAsync("After tapped");
    }
}
