using RDCore.HexIDE.Platform;
using RDCore.HexIDE.Resources;
using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Designer;

// The properties that are a picture's file, which a dialog chooses and the project gets a copy of.
internal sealed partial class FormDesignerViewModel
{
    // Whether the user is choosing a file.
    private bool browsing;

    /// <summary>
    /// Asks for the file of a picture and sets it, copied to the project first when it is from elsewhere. One dialog is open at a time.
    /// </summary>
    /// <param name="on">The form the property was listed for: nothing is set once another is shown.</param>
    /// <param name="controls">The controls it was listed for; none for the form.</param>
    /// <param name="property">The property.</param>
    /// <param name="ask">Asks for a file, of those the property takes; null when the user cancels.</param>
    public async Task ChoosePictureAsync(FormItem? on, IReadOnlyList<DesignerControlName> controls, DesignerProperty property,
        Func<DesignerPictureFiles, Task<string?>> ask)
    {
        if (browsing || on != Form || property.PictureFiles is not { } offered)
        {
            return;
        }

        string? chosen;
        browsing = true;
        try
        {
            chosen = await ask(offered);
        }
        catch (Exception ex)
        {
            Say(Strings.DesignerFailed(Failures.Describe(ex)));
            return;
        }
        finally
        {
            browsing = false;
        }

        if (chosen is not null && on == Form)
        {
            await SetPictureAsync(controls, property.Name, chosen);
        }
    }

    /// <summary>
    /// Takes a picture away. One the document holds itself has an empty value already.
    /// </summary>
    /// <param name="on">The form the property was listed for: nothing is done once another is shown.</param>
    /// <param name="controls">The controls it was listed for; none for the form.</param>
    /// <param name="property">The property.</param>
    public Task RemovePictureAsync(FormItem? on, IReadOnlyList<DesignerControlName> controls, DesignerProperty property) => on != Form || property.IsDefault
        ? Task.CompletedTask
        : ActAsync(new DesignerAction { Kind = DesignerActionKind.Set, Controls = controls, Property = property.Name, Value = string.Empty });

    // Sets a picture to the file chosen, whose copy in the project goes when the form doesn't take it.
    private async Task SetPictureAsync(IReadOnlyList<DesignerControlName> controls, string property, string chosen)
    {
        string? copy = null;
        try
        {
            await ChangeAsync(async (server, current, token) =>
            {
                // The form's project may not be what it was when the dialog was opened.
                var answer = await server.DesignerPropertiesAsync(
                    new DesignerPropertiesParams { Uri = new Uri(current.Path), Text = current.Text, Controls = [.. controls.Select(Current)] }, token);
                if (answer.Properties.FirstOrDefault(each => each.Name == property)?.PictureFiles is not { } offered)
                {
                    throw new RefusedException(answer.Problem ?? Strings.DesignerFileChanged(Path.GetFileName(current.Path)));
                }

                var placed = await PlaceAsync(offered, chosen);
                copy = placed.Copy;
                var change = await EditAsync(server, current,
                    new DesignerAction { Kind = DesignerActionKind.Set, Controls = controls, Property = property, Value = placed.Path }, token);
                if (change is null)
                {
                    // The form names that file already, which was gone.
                    copy = null;
                }

                return change is null ? null : change with { Written = () => copy = null };
            });
        }
        finally
        {
            if (copy is { } left)
            {
                await Task.Run(() => DeleteCopy(left));
            }
        }
    }

    private async Task<PlacedPicture> PlaceAsync(DesignerPictureFiles offered, string chosen)
    {
        try
        {
            return await Task.Run(() => PictureFiles.Place(files, offered.ProjectFolder!.LocalPath, offered.CopyFolder!.LocalPath, chosen));
        }
        catch (Exception ex)
        {
            throw new RefusedException(Strings.DesignerPictureNotCopied(Failures.Describe(ex)));
        }
    }

    private void DeleteCopy(string copy)
    {
        try
        {
            files.Delete(copy);
        }
        catch (Exception ex)
        {
            Failures.Record(ex);
        }
    }
}
