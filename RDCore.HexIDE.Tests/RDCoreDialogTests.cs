using System.Reflection;
using Avalonia.Controls;
using RDCore.HexIDE.Platform;

namespace RDCore.HexIDE.Tests;

[TestClass]
public sealed class RDCoreDialogTests
{
    private const byte NewObject = 0x73;

    [TestMethod]
    [DataRow("Items of cboTree", "Items of cboTree - RDCore")]
    [DataRow("RDCore platform", "RDCore platform")]
    [DataRow("Plateforme RDCore", "Plateforme RDCore")]
    public void The_title_of_a_window_says_RDCore(string of, string title) => Assert.AreEqual(title, RDCoreDialog.TitleOf(of));

    [TestMethod]
    public void The_add_in_carries_the_icon()
    {
        using var icon = typeof(RDCoreDialog).Assembly.GetManifestResourceStream(RDCoreDialog.IconResource);

        Assert.IsNotNull(icon);
    }

    // A window made another way would show HexIDE's icon.
    [TestMethod]
    public void Every_window_of_the_add_in_is_an_RDCore_dialog()
    {
        var types = typeof(RDCoreDialog).Assembly.GetTypes();
        var windows = types.Where(type => type.IsSubclassOf(typeof(Window)) && type != typeof(RDCoreDialog)).ToList();

        Assert.IsNotEmpty(windows);
        Assert.AreEqual("", string.Join(", ", windows.Where(type => !type.IsSubclassOf(typeof(RDCoreDialog)))));
        Assert.AreEqual("", string.Join(", ", types.Where(MakesAPlainWindow)));
    }

    // Whether any of a type's code has "new Window": the instruction that makes an object, followed by that constructor.
    private static bool MakesAPlainWindow(Type type) => type
        .GetMembers(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
        .OfType<MethodBase>()
        .Any(method =>
        {
            var code = method.GetMethodBody()?.GetILAsByteArray() ?? [];
            return Enumerable.Range(0, Math.Max(0, code.Length - 4))
                .Any(at => code[at] == NewObject && IsWindowsConstructor(method.Module, BitConverter.ToInt32(code, at + 1)));
        });

    private static bool IsWindowsConstructor(Module module, int token)
    {
        // The byte may be a part of another instruction: only a reference to a member is asked about.
        if (token >>> 24 is not 0x0A)
        {
            return false;
        }

        try
        {
            return module.ResolveMember(token) is ConstructorInfo { DeclaringType: var made } && made == typeof(Window);
        }
        catch (Exception ex) when (ex is ArgumentException or BadImageFormatException)
        {
            return false;
        }
    }
}
