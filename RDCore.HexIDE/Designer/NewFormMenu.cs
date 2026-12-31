using HexIDE.Addins;
using RDCore.HexIDE.Resources;
using RDCore.HexIDE.Server;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// New Form where HexIDE lets an add-in put a command: Add-Ins &gt; RDCore, and HexIDE's commands. It is there only while it is offered; HexIDE's
/// menu items can't be hidden, so they are added and taken out, and HexIDE puts an added one last in its menu. An add-in can put nothing in the
/// Project window or the File menu.
/// </summary>
/// <remarks>
/// It is offered while an RDCore project is open (<see cref="RDCoreServer.MakesForms"/>), whether its server has started or not, unless the server
/// is too old to make forms.
/// </remarks>
internal sealed class NewFormMenu : IDisposable
{
    /// <summary>
    /// The command's id, which is the one RDCore's VS Code extension has.
    /// </summary>
    internal const string CommandId = "rdcore.newForm";

    private readonly IHexIdeHost host;
    private readonly RDCoreServer server;
    private readonly Action invoke;
    private readonly Action<Action> post;
    private IDisposable? menu;
    private IDisposable? command;
    private bool disposed;

    /// <param name="host">HexIDE.</param>
    /// <param name="server">The language server, which says whether it makes forms.</param>
    /// <param name="invoke">The command.</param>
    /// <param name="post">Runs on HexIDE's UI thread.</param>
    public NewFormMenu(IHexIdeHost host, RDCoreServer server, Action invoke, Action<Action> post)
    {
        this.host = host;
        this.server = server;
        this.invoke = invoke;
        this.post = post;
        server.MakesFormsChanged += OnChanged;
    }

    private void OnChanged() => post(Show);

    private void Show()
    {
        var offered = !disposed && server.MakesForms;
        if (offered == (menu is not null))
        {
            return;
        }

        if (!offered)
        {
            TakeOut();
            return;
        }

        menu = host.Menus.Add(RDCoreAddin.MenuPath, Strings.NewFormMenu, null, invoke);
        command = host.RegisterCommand(CommandId, Strings.NewFormMenu, invoke);
    }

    private void TakeOut()
    {
        command?.Dispose();
        menu?.Dispose();
        (command, menu) = (null, null);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        disposed = true;
        server.MakesFormsChanged -= OnChanged;
        TakeOut();
    }
}
