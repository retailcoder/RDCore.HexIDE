using RDCore.HexIDE.Projects;
using RDCore.HexIDE.Resources;
using RDCore.SDK.Client;
using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Designer;

// The items of a property that is a collection, which a dialog changes and keeps open until they are saved.
internal sealed partial class FormDesignerViewModel
{
    // The reading of the form's text that the properties listed are of.
    private int listedAt;

    /// <summary>
    /// Opens the dialog of a property's items, and saves what it gives.
    /// </summary>
    /// <param name="on">The form the property was listed for.</param>
    /// <param name="controls">The controls it was listed for; none for the form.</param>
    /// <param name="property">The property.</param>
    /// <param name="ask">
    /// Shows the dialog over the items until it closes. It is given what saves the items: null when they are saved, else why they are not.
    /// </param>
    public Task ChooseItemsAsync(FormItem? on, IReadOnlyList<DesignerControlName> controls, DesignerProperty property,
        Func<DesignerItems, Func<IReadOnlyList<DesignerItem>, Task<string?>>, Task> ask)
    {
        if (on != Form || property.Items is not { } items)
        {
            return Task.CompletedTask;
        }

        var since = listedAt;
        return ask(items, chosen => SetItemsAsync(on, since, controls, property, chosen));
    }

    // All the items as one action, and so one Undo. A text that changed while the dialog was open takes them when its items are those shown.
    private async Task<string?> SetItemsAsync(FormItem? on, int since, IReadOnlyList<DesignerControlName> controls, DesignerProperty property,
        IReadOnlyList<DesignerItem> items)
    {
        if (on != Form)
        {
            return Strings.DesignerItemsChanged;
        }

        var change = new DialogChange(since, async (server, current, token) =>
        {
            var answer = await server.DesignerPropertiesAsync(
                new DesignerPropertiesParams { Uri = new Uri(current.Path), Text = current.Text, Controls = [.. controls.Select(Current)] }, token);
            return answer.Properties.FirstOrDefault(each => each.Name == property.Name) is { IsReadOnly: false } now
                && ItemTable.Same(now.Items, property.Items);
        });
        await ActAsync(new DesignerAction { Kind = DesignerActionKind.Set, Controls = controls, Property = property.Name, Items = items }, change);
        return change.Failure;
    }

    // Whether a dialog's change goes on: the form's text is the one its items are of, or has them still.
    private async Task<bool> StillShownAsync(RDCorePlatformClient server, FormItem shown, DialogChange dialog, CancellationToken token)
    {
        stamp = string.Empty;
        await ReadIfChangedAsync(shown, token);
        if (reading == dialog.Since || await dialog.IsStillShown(server, document!, token))
        {
            return true;
        }

        await ShowChangedAsync(shown, token);
        dialog.Failure = Strings.DesignerItemsChanged;
        return false;
    }

    // A change from a dialog that stays open until it is saved.
    private sealed class DialogChange(int since, Func<RDCorePlatformClient, ProjectText, CancellationToken, Task<bool>> isStillShown)
    {
        // The reading of the text that what the dialog shows is of.
        public int Since => since;

        // Whether a text has what the dialog shows.
        public Func<RDCorePlatformClient, ProjectText, CancellationToken, Task<bool>> IsStillShown => isStillShown;

        // Why it isn't saved; null once it is.
        public string? Failure { get; set; } = Strings.DesignerNotConnected;
    }
}
