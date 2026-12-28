namespace Ecierge.Uno.App.RuntimeTests;

using System.Threading.Tasks;

using CommunityToolkit.WinUI.Controls;

using Ecierge.Uno.Behaviors;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Xaml.Interactivity;

using global::Uno.UI.RuntimeTests;

/// <summary>
/// The text that <see cref="TokenizingTextBoxBehavior"/> passes to its <see cref="TokenizingTextBox"/> before and after it is attached.
/// </summary>
[TestClass]
[RunsOnUIThread]
public sealed class TokenizingTextBoxBehaviorTests
{
    [TestMethod]
    public async Task Text_set_before_the_behavior_is_attached_must_reach_the_box()
    {
        var behavior = new TokenizingTextBoxBehavior { Text = "abc" };
        var box = new TokenizingTextBox();

        Interaction.GetBehaviors(box).Add(behavior);
        await UIHelper.Load(box);

        Assert.AreEqual("abc", box.Text, "The box did not get the text that was set before the behavior was attached.");
        Assert.AreEqual("abc", behavior.Text, "Attaching the behavior changed its own text.");
    }

    [TestMethod]
    public async Task Attaching_a_behavior_without_text_must_keep_the_text_of_the_box()
    {
        var box = new TokenizingTextBox { Text = "own" };

        Interaction.GetBehaviors(box).Add(new TokenizingTextBoxBehavior());
        await UIHelper.Load(box);

        Assert.AreEqual("own", box.Text, "A behavior without text cleared the text of the box.");
    }

    [TestMethod]
    public async Task Text_set_on_an_attached_behavior_must_reach_the_box()
    {
        var behavior = new TokenizingTextBoxBehavior { Text = "abc" };
        var box = new TokenizingTextBox();
        Interaction.GetBehaviors(box).Add(behavior);
        await UIHelper.Load(box);

        behavior.Text = "abcd";
        await UIHelper.WaitForIdle();

        Assert.AreEqual("abcd", box.Text, "The box did not get the new text of the attached behavior.");
    }
}
