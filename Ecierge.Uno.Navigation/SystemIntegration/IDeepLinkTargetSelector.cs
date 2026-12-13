namespace Ecierge.Uno.Navigation;

using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Chooses the windows that open a link which reaches the application while it runs.
/// </summary>
/// <remarks>
/// The windows of an application share one <see cref="IDeepLinkSource"/>, so every link concerns all of them. Unless the
/// application registers a selector of its own, the link is opened by the window that was connected first, which is the
/// main window of most applications, and by the next one after that window is closed.
/// </remarks>
public interface IDeepLinkTargetSelector
{
    /// <summary>
    /// Chooses the windows that open the link.
    /// </summary>
    /// <param name="link">The link.</param>
    /// <param name="roots">
    /// The root navigators of the open windows, in the order in which the windows were connected. There is at least one.
    /// </param>
    /// <returns>The root navigators of the windows that open the link. The link is ignored when there are none.</returns>
    IEnumerable<Navigator> Select(Uri link, IReadOnlyList<Navigator> roots);
}

/// <summary>
/// Opens every link in the window that was connected first among those that are open.
/// </summary>
internal sealed class FirstWindowDeepLinkTargetSelector : IDeepLinkTargetSelector
{
    /// <inheritdoc />
    public IEnumerable<Navigator> Select(Uri link, IReadOnlyList<Navigator> roots) => roots.Take(1);
}