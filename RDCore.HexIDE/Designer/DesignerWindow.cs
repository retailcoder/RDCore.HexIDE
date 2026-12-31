using HexIDE.Addins;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// The designer's tool window, which comes to the front when it is asked for. HexIDE gives the keyboard to a tool that is open among the code
/// windows, and leaves the code in front of it: taken out and put back, the tool returns to its place, in front.
/// </summary>
/// <param name="register">Registers the window with HexIDE. It is given the same content each time.</param>
/// <param name="isShown">Whether the window's content shows.</param>
/// <param name="later">Runs on HexIDE's UI thread, once it has done what it was asked.</param>
internal sealed class DesignerWindow(Func<IToolWindowHandle> register, Func<bool> isShown, Action<Action> later) : IDisposable
{
    private IToolWindowHandle handle = register();
    private bool disposed;

    /// <summary>
    /// Opens the window, or brings it to the front.
    /// </summary>
    public void Show()
    {
        handle.Show();
        later(() =>
        {
            if (disposed || isShown())
            {
                return;
            }

            handle.Dispose();
            handle = register();
            handle.Show();
        });
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        disposed = true;
        handle.Dispose();
    }
}
