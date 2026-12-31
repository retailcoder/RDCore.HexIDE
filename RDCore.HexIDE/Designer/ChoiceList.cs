using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// The list under a property's text that also takes text of its own: what it lists, which choice is the active one, and what is set. Opened over a value it
/// lists every choice: only what the user types then filters it.
/// </summary>
/// <param name="choices">The choices.</param>
/// <param name="value">The property's value, or null when the selected controls differ.</param>
internal sealed class ChoiceList(IReadOnlyList<DesignerChoice> choices, string? value)
{
    private const int Page = 10;

    private string? value = value;

    /// <summary>The field's text.</summary>
    public string Text { get; private set; } = value ?? string.Empty;

    /// <summary>The choices listed.</summary>
    public IReadOnlyList<DesignerChoice> Listed { get; private set; } = [];

    /// <summary>The place in <see cref="Listed"/> of the choice Enter takes, or -1.</summary>
    public int Active { get; private set; } = -1;

    /// <summary>Whether the list is open.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Whether the text is typed and neither set nor given up.</summary>
    public bool IsTyped { get; private set; }

    /// <summary>
    /// Opens the whole list, on the choice the field has.
    /// </summary>
    public void Open() => Show(choices, IndexOf(choices, choice => choice.Value == (IsTyped ? Text : value)));

    /// <summary>
    /// Filters the list by the text the user made of the field's: a text no choice has lists them all.
    /// </summary>
    /// <param name="text">The text.</param>
    public void Type(string text)
    {
        (Text, IsTyped) = (text, true);
        var typed = text.Trim();
        DesignerChoice[] matches = [.. choices.Where(choice => choice.Label.Contains(typed, StringComparison.CurrentCultureIgnoreCase))];
        if (typed.Length == 0 || matches.Length == 0)
        {
            Show(choices, -1);
            return;
        }

        var best = IndexOf(matches, choice => Is(choice, typed));
        best = best >= 0 ? best : IndexOf(matches, choice => choice.Label.StartsWith(typed, StringComparison.CurrentCultureIgnoreCase));
        Show(matches, Math.Max(best, 0));
    }

    /// <summary>
    /// Moves in the open list, as far as its ends.
    /// </summary>
    /// <param name="by">How many choices down, or up when negative.</param>
    public void Move(int by) => Active = Math.Clamp(Active + by, 0, Listed.Count - 1);

    /// <summary>
    /// Moves by as many choices as a page key does.
    /// </summary>
    /// <param name="down">Whether down.</param>
    public void MovePage(bool down) => Move(down ? Page : -Page);

    /// <summary>
    /// Takes the active choice, or the text when there is none.
    /// </summary>
    /// <returns>The value to set, or null when it is the one the property has.</returns>
    public string? Take() => IsOpen && Active >= 0 ? Take(Listed[Active].Value) : TakeText();

    /// <summary>
    /// Takes a choice of <see cref="Listed"/>, as a click does.
    /// </summary>
    /// <param name="index">Its place.</param>
    /// <returns>The value to set, or null when it is the one the property has.</returns>
    public string? Take(int index) => Take(Listed[index].Value);

    /// <summary>
    /// Leaves the field: its text is taken when the user typed it, whatever choice is active.
    /// </summary>
    /// <returns>The value to set, or null when it is the one the property has.</returns>
    public string? Leave() => IsTyped ? TakeText() : Close();

    /// <summary>
    /// Closes the list and brings the value back.
    /// </summary>
    public void Cancel()
    {
        Text = value ?? string.Empty;
        IsTyped = false;
        Close();
    }

    /// <summary>
    /// Closes the list and leaves what is typed.
    /// </summary>
    /// <returns>Null: nothing is set.</returns>
    public string? Close()
    {
        IsOpen = false;
        return null;
    }

    // A choice typed in full is the choice, whatever its case.
    private string? TakeText() => Take(choices.FirstOrDefault(choice => Is(choice, Text.Trim()))?.Value ?? Text);

    private string? Take(string taken)
    {
        // Several values show as no text: leaving it empty changes none of them.
        var isNew = taken != (value ?? string.Empty);
        if (isNew)
        {
            value = taken;
        }

        Cancel();
        return isNew ? taken : null;
    }

    private void Show(IReadOnlyList<DesignerChoice> listed, int active) => (Listed, Active, IsOpen) = (listed, active, true);

    private static bool Is(DesignerChoice choice, string text) => choice.Label.Equals(text, StringComparison.CurrentCultureIgnoreCase);

    private static int IndexOf(IReadOnlyList<DesignerChoice> of, Func<DesignerChoice, bool> matches)
    {
        for (var i = 0; i < of.Count; i++)
        {
            if (matches(of[i]))
            {
                return i;
            }
        }

        return -1;
    }
}
