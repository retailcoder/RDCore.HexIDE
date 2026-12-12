using RDCore.SDK.Client;
using RDCore.SDK.Platform;

namespace RDCore.PlatformInstaller;

/// <summary>
/// A platform on the machine that no installer deployed, as an unpacked release archive leaves one: what its
/// <c>rdcore.json</c> and its <c>release.json</c> say of it, as the SDK reads them.
/// </summary>
/// <param name="Root">Its platform root, the folder that holds <c>rdcore.json</c>.</param>
/// <param name="Version">The version its <c>rdcore.json</c> names, as it is written there; empty when it names none.</param>
/// <param name="RuntimeIdentifier">The runtime identifier its <c>rdcore.json</c> names, or null when it names none.</param>
/// <param name="HostService">The full path of the <c>rdc</c> executable its <c>rdcore.json</c> names, or null when it names none.</param>
/// <param name="HasReleaseInfo">Whether it has a <c>release.json</c>, as a release's platform has and a development build doesn't.</param>
/// <param name="ProtocolsVersion">
/// The RDCore.SDK.Protocols version its <c>release.json</c> says it was built with (<see cref="PlatformReleaseManifest.ProtocolsVersion"/>,
/// which reads the <c>sdk</c> entry of a release.json that has no <c>protocols</c>), or null when it says none, or is not a release
/// manifest. It is the SDK's version when the release.json has no <c>protocols</c>: never print it as a Protocols version.
/// </param>
public sealed record PlatformFolder(string Root, string Version, string? RuntimeIdentifier, string? HostService, bool HasReleaseInfo,
    PlatformVersion? ProtocolsVersion)
{
    /// <summary>
    /// The platform at <paramref name="root"/>, or null when the folder isn't one: it has no <c>rdcore.json</c> that can be
    /// read, or not the language server that <c>rdcore.json</c> names, inside the folder
    /// (<see cref="RDCoreLanguageServerLaunch.FindLanguageServer"/>).
    /// </summary>
    /// <param name="root">The folder.</param>
    public static PlatformFolder? Read(string root)
    {
        try
        {
            var full = Path.GetFullPath(root);
            if (!Directory.Exists(full) || PlatformInstaller.Flaw(full) is not null)
            {
                return null;
            }

            var manifest = RDCoreLanguageServerLaunch.ReadManifest(full);
            var hasReleaseInfo = File.Exists(Path.Combine(full, PlatformReleaseManifest.FileName));
            var host = NoneIfEmpty(manifest.HostService) is { } named
                ? Path.GetFullPath(Path.Combine(full, named.Replace('\\', '/').Replace('/', Path.DirectorySeparatorChar)))
                : null;
            return new PlatformFolder(full, manifest.PlatformVersion, NoneIfEmpty(manifest.RuntimeIdentifier), host, hasReleaseInfo,
                hasReleaseInfo ? ProtocolsOf(full) : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return null;
        }
    }

    // a release.json that is too big, or is not one, says nothing of the RDCore.SDK.Protocols: its folder is still one that has one.
    private static PlatformVersion? ProtocolsOf(string root)
    {
        try
        {
            return PlatformReleaseManifest.Read(root)?.ProtocolsVersion;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether it was built with an RDCore.SDK.Protocols compatible with <paramref name="protocols"/>, the one a client was built
    /// with, by the package's rule (<see cref="PlatformVersion.IsCompatibleWith"/>). One that does not say is not.
    /// </summary>
    /// <param name="protocols">The RDCore.SDK.Protocols version the client was built with.</param>
    public bool IsBuiltWith(PlatformVersion protocols) => ProtocolsVersion is { } built && built.IsCompatibleWith(protocols);

    /// <summary>Whether it was built for <paramref name="runtimeIdentifier"/>; one whose <c>rdcore.json</c> names none is taken to be.</summary>
    /// <param name="runtimeIdentifier">The runtime identifier, as <see cref="PlatformInstallerOptions.MachineRuntimeIdentifier"/>.</param>
    public bool IsFor(string runtimeIdentifier) =>
        RuntimeIdentifier is null || string.Equals(RuntimeIdentifier, runtimeIdentifier, StringComparison.OrdinalIgnoreCase);

    private static string? NoneIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
