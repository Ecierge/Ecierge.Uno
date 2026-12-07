namespace Ecierge.Uno.App.RuntimeTests;

using System.Threading.Tasks;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using global::Uno.UI.RuntimeTests;

/// <summary>
/// Replaces the template of a loaded control, for the tests of the controls and behaviors that hold on to a part of a template.
/// </summary>
internal static class TemplateReplacement
{
    /// <summary>
    /// Takes the template away from the control and gives it back while the control stays loaded, which builds a new visual tree, and returns the part of that tree that replaces <paramref name="oldPart"/>.
    /// </summary>
    public static async Task<TPart> ReplaceTemplateAsync<TPart>(this Control control, TPart oldPart)
        where TPart : FrameworkElement
    {
        var template = control.Template;

        control.Template = null!;
        await UIHelper.WaitForIdle();
        control.Template = template;

        // Uno does not apply the new template of a loaded control until something asks for it, which is what a measure pass of the control would do
        control.ApplyTemplate();
        await UIHelper.WaitForIdle();

        var newPart = UIHelper.GetChild<TPart>(oldPart.Name, control);
        if (ReferenceEquals(newPart, oldPart)) Assert.Inconclusive("The template was not applied again on this head.");

        return newPart;
    }
}
