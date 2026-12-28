namespace RDCore.HexIDE.Designer;

/// <summary>
/// The designer window's own Undo and Redo: the form's text before and after each finished action, as HexIDE's undo knows nothing of
/// an add-in's window.
/// </summary>
internal sealed class EditHistory
{
    // A form can hold megabytes of pictures.
    private const int Longest = 100;

    private readonly List<string> undo = [];
    private readonly Stack<string> redo = new();

    /// <summary>
    /// Whether there is an action to undo.
    /// </summary>
    public bool CanUndo => undo.Count > 0;

    /// <summary>
    /// Whether there is an undone action to do again.
    /// </summary>
    public bool CanRedo => redo.Count > 0;

    /// <summary>
    /// The text the last action was made on.
    /// </summary>
    public string Earlier => undo[^1];

    /// <summary>
    /// The text the last undone action made.
    /// </summary>
    public string Later => redo.Peek();

    /// <summary>
    /// An action is saved: what was undone before it can't be done again.
    /// </summary>
    /// <param name="before">The text it was made on.</param>
    public void Did(string before)
    {
        redo.Clear();
        Push(before);
    }

    /// <summary>
    /// <see cref="Earlier"/> is saved.
    /// </summary>
    /// <param name="from">The text it replaced.</param>
    public void Undid(string from)
    {
        undo.RemoveAt(undo.Count - 1);
        redo.Push(from);
    }

    /// <summary>
    /// <see cref="Later"/> is saved.
    /// </summary>
    /// <param name="from">The text it replaced.</param>
    public void Redid(string from)
    {
        redo.Pop();
        Push(from);
    }

    /// <summary>
    /// Another program or another form changed the text: nothing earlier applies to it.
    /// </summary>
    public void Clear()
    {
        undo.Clear();
        redo.Clear();
    }

    private void Push(string text)
    {
        undo.Add(text);
        if (undo.Count > Longest)
        {
            undo.RemoveAt(0);
        }
    }
}
