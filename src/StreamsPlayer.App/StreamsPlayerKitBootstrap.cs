using Sza.UiKit.Model;
using Sza.UiKit.Shell;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0353: additive <see cref="KitApp"/> bootstrap for StreamsPlayer's native-WPF <see cref="App"/>.
/// </summary>
internal static class StreamsPlayerKitBootstrap
{
    private static StreamsPlayerKitHost? _host;
    private static KitCatalog? _catalog;

    internal static StreamsPlayerKitHost Ensure()
    {
        if (_host is null || _catalog is null)
        {
            _host = new StreamsPlayerKitHost();
            _catalog = new KitCatalog("streamsplayer", [], []);
        }

        KitApp.Ensure(_host, _catalog);
        return _host;
    }

    internal static void Shutdown()
    {
        if (_host is null)
        {
            return;
        }

        KitApp.CloseAll();
        _host.Detach();
    }
}
