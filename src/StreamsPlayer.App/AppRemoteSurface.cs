using System.Security.Principal;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0342 / <c>REMOTE-CONTROL</c> rules 20 and 27: what this running copy offers other devices - the manifest of
/// the build, less a verb the copy cannot run as the contract asks. A copy started as administrator could run another
/// device's command only elevated, so it does not offer the terminal verb at all: a verb is never listed and then
/// refused.
/// </summary>
internal static class AppRemoteSurface
{
    private static readonly Lazy<bool> Elevated = new(ReadElevation);
    private static readonly Lazy<AppCommandManifest> Offered = new(Build);

    internal static bool IsElevated => Elevated.Value;

    internal static AppCommandManifest Manifest => Offered.Value;

    internal static bool Offers(string verb) => Manifest.Find(verb) is not null;

    private static AppCommandManifest Build()
    {
#if !STORE_BUILD
        if (IsElevated)
        {
            return AppCommandManifest.Embedded.Without(entry => entry.Name == RemoteExec.Verb);
        }
#endif
        return AppCommandManifest.Embedded;
    }

    private static bool ReadElevation()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
}
