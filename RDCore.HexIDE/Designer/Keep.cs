using Avalonia.Controls;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// Changes a list of controls in place.
/// </summary>
/// <remarks>
/// A control that is taken out of the window loses the pointer pressed on it, the keyboard and its open list: an answer of the language server
/// takes out and moves only what it has to, so that a click pressed while it arrives isn't lost.
/// </remarks>
internal static class Keep
{
    /// <summary>
    /// Makes a panel's children <paramref name="wanted"/>, in that order; one already where it belongs stays there.
    /// </summary>
    /// <param name="children">The panel's children.</param>
    /// <param name="wanted">What it is to hold, each once.</param>
    public static void Only(Controls children, IReadOnlyList<Control> wanted) =>
        Only(wanted, () => children.Count, i => children[i], children.RemoveAt, children.Insert);

    /// <summary>
    /// The same for the items of a list box.
    /// </summary>
    /// <param name="items">The list box's items.</param>
    /// <param name="wanted">What it is to hold, each once.</param>
    public static void Only(ItemCollection items, IReadOnlyList<Control> wanted) =>
        Only(wanted, () => items.Count, i => items[i] as Control, items.RemoveAt, items.Insert);

    private static void Only(IReadOnlyList<Control> wanted, Func<int> count, Func<int, Control?> at, Action<int> removeAt, Action<int, Control> insert)
    {
        for (var i = count() - 1; i >= 0; i--)
        {
            if (!wanted.Contains(at(i)))
            {
                removeAt(i);
            }
        }

        for (var i = 0; i < wanted.Count; i++)
        {
            if (i < count() && at(i) == wanted[i])
            {
                continue;
            }

            for (var later = i + 1; later < count(); later++)
            {
                if (at(later) == wanted[i])
                {
                    removeAt(later);
                    break;
                }
            }

            insert(i, wanted[i]);
        }
    }
}
