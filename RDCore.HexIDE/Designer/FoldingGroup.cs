using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// A group that folds, by mouse and keyboard, and stays as it was left.
/// </summary>
internal sealed class FoldingGroup : Expander
{
    private readonly FoldedGroups folds;
    private readonly string key;

    public FoldingGroup(FoldedGroups folds, string key, string heading)
    {
        this.folds = folds;
        this.key = key;
        Header = new TextBlock { Text = heading, FontWeight = FontWeight.Bold, TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTip.SetTip((Control)Header, heading);
        Content = Rows;
        IsExpanded = !folds.IsFolded(key);
        HorizontalAlignment = HorizontalAlignment.Stretch;
        Padding = new(0);
        PropertyChanged += OnExpandedChanged;
        RowHighlight.OfHeading(this);
    }

    /// <summary>
    /// What the group holds, one under the other.
    /// </summary>
    public StackPanel Rows { get; } = new();

    // The theme's template is an Expander's.
    protected override Type StyleKeyOverride => typeof(Expander);

    private void OnExpandedChanged(object? sender, AvaloniaPropertyChangedEventArgs change)
    {
        if (change.Property == IsExpandedProperty)
        {
            folds.Fold(key, !IsExpanded);
        }
    }
}
