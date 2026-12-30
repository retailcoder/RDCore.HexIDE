namespace RDCore.HexIDE.Designer;

/// <summary>
/// A file an action of the designer writes: what it holds before the action and after it.
/// </summary>
/// <param name="Path">The file.</param>
/// <param name="Before">Its bytes before.</param>
/// <param name="After">Its bytes after.</param>
internal sealed record FileChange(string Path, byte[] Before, byte[] After)
{
    /// <summary>
    /// The change that takes this one back.
    /// </summary>
    public FileChange Reversed => new(Path, After, Before);
}

/// <summary>
/// The designer window's own Undo and Redo: the files each finished action wrote, as HexIDE's undo knows nothing of an add-in's window.
/// </summary>
internal sealed class EditHistory
{
    // A form can hold megabytes of pictures.
    private const int Longest = 100;

    private readonly List<IReadOnlyList<FileChange>> undo = [];
    private readonly Stack<IReadOnlyList<FileChange>> redo = new();

    /// <summary>
    /// Whether there is an action to undo.
    /// </summary>
    public bool CanUndo => undo.Count > 0;

    /// <summary>
    /// Whether there is an undone action to do again.
    /// </summary>
    public bool CanRedo => redo.Count > 0;

    /// <summary>
    /// The files of the last action.
    /// </summary>
    public IReadOnlyList<FileChange> Earlier => undo[^1];

    /// <summary>
    /// The files of the last undone action.
    /// </summary>
    public IReadOnlyList<FileChange> Later => redo.Peek();

    /// <summary>
    /// An action is saved: what was undone before it can't be done again.
    /// </summary>
    /// <param name="action">The files it wrote.</param>
    public void Did(IReadOnlyList<FileChange> action)
    {
        redo.Clear();
        Push(action);
    }

    /// <summary>
    /// <see cref="Earlier"/> is taken back.
    /// </summary>
    public void Undid()
    {
        redo.Push(undo[^1]);
        undo.RemoveAt(undo.Count - 1);
    }

    /// <summary>
    /// <see cref="Later"/> is done again.
    /// </summary>
    public void Redid() => Push(redo.Pop());

    /// <summary>
    /// <see cref="Earlier"/> can't be taken back, and what came before it still can.
    /// </summary>
    public void ForgetEarlier() => undo.RemoveAt(undo.Count - 1);

    /// <summary>
    /// <see cref="Later"/> can't be done again.
    /// </summary>
    public void ForgetLater() => redo.Pop();

    /// <summary>
    /// Another program or another form changed the text: nothing earlier applies to it.
    /// </summary>
    public void Clear()
    {
        undo.Clear();
        redo.Clear();
    }

    private void Push(IReadOnlyList<FileChange> action)
    {
        undo.Add(action);
        if (undo.Count > Longest)
        {
            undo.RemoveAt(0);
        }
    }
}
