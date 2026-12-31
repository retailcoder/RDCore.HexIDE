using System.Globalization;
using Avalonia;
using Avalonia.Controls;

namespace RDCore.HexIDE.Resources;

/// <summary>
/// The language HexIDE shows. HexIDE sets the culture of its threads to the invariant one and gives an add-in no other word of its language, but
/// the application's resources name it.
/// </summary>
internal static class IdeLanguage
{
    private const string Key = "Ide.Language";

    /// <summary>
    /// Has the add-in's texts follow HexIDE's language, until what it returns is disposed.
    /// </summary>
    public static IDisposable? Follow()
    {
        if (Application.Current is not { } application)
        {
            return null;
        }

        void Read() =>
            Strings.Culture = application.TryGetResource(Key, null, out var language) ? CultureOf(language) : null;
        void OnChanged(object? sender, ResourcesChangedEventArgs e) => Read();
        Read();
        application.ResourcesChanged += OnChanged;
        return new Following(() => application.ResourcesChanged -= OnChanged);
    }

    /// <summary>
    /// The culture of the language HexIDE names; null for one that has none, such as its trial languages for translators.
    /// </summary>
    /// <param name="language">The resource.</param>
    public static CultureInfo? CultureOf(object? language)
    {
        try
        {
            return language is string { Length: > 0 } name ? CultureInfo.GetCultureInfo(name, predefinedOnly: true) : null;
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    private sealed class Following(Action end) : IDisposable
    {
        public void Dispose() => end();
    }
}
