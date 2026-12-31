namespace RDCore.HexIDE.Designer;

/// <summary>
/// The groups of the toolbox and of the property list the user folded, kept for the next session.
/// </summary>
/// <param name="folded">Those folded before.</param>
/// <param name="save">Keeps them.</param>
internal sealed class FoldedGroups(IEnumerable<string> folded, Action<IReadOnlyList<string>> save)
{
    private readonly HashSet<string> folded = new(folded, StringComparer.Ordinal);

    /// <summary>
    /// Whether a group is folded.
    /// </summary>
    /// <param name="group">The group, such as <c>property/Appearance</c>.</param>
    public bool IsFolded(string group) => folded.Contains(group);

    /// <summary>
    /// Folds a group or opens it.
    /// </summary>
    /// <param name="group">The group.</param>
    /// <param name="fold">Whether it is folded.</param>
    public void Fold(string group, bool fold)
    {
        if (fold ? folded.Add(group) : folded.Remove(group))
        {
            save([.. folded.Order(StringComparer.Ordinal)]);
        }
    }
}
