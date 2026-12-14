using System.Collections.Concurrent;
using System.Windows;
using StreamsPlayer.Core;
using Sza.UiKit.Model;
using Sza.UiKit.Shell;

namespace StreamsPlayer.App;

/// <summary>
/// Metadata for one destination in the kit settings navigation rail.
/// </summary>
internal sealed record KitSettingsPageDescriptor(
    string Id,
    int RailIndex,
    int PersistedIndex,
    string NameKey,
    string DescKey,
    string Glyph,
    string IdentityInk,
    string HelpId,
    string[] KeywordKeys);

/// <summary>
/// STRWIN-0361..0365: defines the <c>Sza.UiKit 0.6.0</c> settings shell (<see cref="WindowSpec"/>,
/// 8-page <see cref="NavTree"/>, narrow drawer, search keywords, Expand/Collapse all, help anchors,
/// and builder registry).
/// </summary>
internal static class KitSettingsShell
{
    internal const string WindowId = "settings";
    internal const int LibraryPageIndex = 1;
    internal const int ExchangePageIndex = 5;
    internal const int BroadcastPageIndex = 6;
    internal const string TimingLogVariable = "STREAMSPLAYER_SETTINGS_TIMING_LOG";
    internal const int DefaultWidth = 760;
    internal const int DefaultHeight = 640;
    internal const int MinWidth = 640;
    internal const int MinHeight = 480;

    internal const string GeneralPageId = "general";
    internal const string LibraryPageId = "library";
    internal const string PlaybackPageId = "playback";
    internal const string AudioPageId = "audio";
    internal const string FilesPageId = "files";
    internal const string ExchangePageId = "exchange";
    internal const string BroadcastPageId = "broadcast";
    internal const string AboutPageId = "about";

    internal static readonly IReadOnlyList<KitSettingsPageDescriptor> Pages =
    [
        new(
            GeneralPageId,
            RailIndex: 0,
            PersistedIndex: 0,
            "SettingsGeneral",
            "SettingsGeneralDesc",
            "app.settings",
            "NavInkGeneral",
            "settings.general",
            [
                "SettingsGeneralBasics", "SettingsGeneralInterface", "SettingsGeneralView", "SettingsGeneralCommands",
                "Language", "MachineTranslationNotice", "ThemeLabel", "ThemeHint",
                "InterfaceSizeLabel", "InterfaceSizeHint", "InputProfileLabel", "InputProfileHint",
                "StreamTileSizeLabel", "TileSizeHint", "AnimatedBackdrop", "AnimatedBackdropHint",
                "MinimizeToTray", "MinimizeToTrayHint",
                "AcceptsRestrictedCommands", "AcceptsRestrictedCommandsHint"
            ]),
        new(
            LibraryPageId,
            RailIndex: 1,
            PersistedIndex: 1,
            "SettingsLibrary",
            "SettingsLibraryDesc",
            "view.grid",
            "NavInkLibrary",
            "settings.library",
            [
                "SettingsContentFilters", "StreamCatalogSettings", "PlaylistPortability", "TvScheduleTitle",
                "HideAdultContent", "UpdateStreamPreviews", "ManageHiddenOpen", "StreamPreferencesOpen",
                "ImportCatalogFromFile", "CatalogSnapshotSettings", "DeleteDownloaded", "DeleteImportedCatalog",
                "ClearBroadcastDatabase", "ImportFromFile", "ImportFromUrl", "ExportAll",
                "ExportPinned", "LibraryBackupTitle", "LibraryBackupExport", "LibraryBackupRestore",
                "LibraryBackupClearWaiting", "TvScheduleAddressName", "TvGuideTitle"
            ]),
        new(
            PlaybackPageId,
            RailIndex: 2,
            PersistedIndex: 2,
            "SettingsPlayback",
            "SettingsPlaybackDesc",
            "media.play",
            "NavInkPlayback",
            "settings.playback",
            [
                "KeepAwakeDuringPlayback", "KeepAwakeHint", "SystemMediaControls", "SmtcHint",
                "ResumePlaybackOnStartup", "ResumePlaybackHint", "VideoBackendLabel", "VideoBackendHint"
            ]),
        new(
            AudioPageId,
            RailIndex: 3,
            PersistedIndex: 3,
            "SettingsAudio",
            "SettingsAudioDesc",
            "media.volume",
            "NavInkAudio",
            "settings.audio",
            [
                "AudioOutputDeviceLabel", "AudioOutputDeviceHint", "AudioChannelModeLabel", "AudioChannelModeHint"
            ]),
        new(
            FilesPageId,
            RailIndex: 4,
            PersistedIndex: 4,
            "SettingsFiles",
            "SettingsFilesDesc",
            "action.choose-folder",
            "NavInkFiles",
            "settings.files",
            [
                "FrameFolderLabel", "FrameFolderHint", "VideoRecordingFolderLabel", "VideoRecordingFolderHint",
                "AudioRecordingFolderLabel", "AudioRecordingFolderHint", "ScreenshotFolderLabel", "ScreenshotFolderHint"
            ]),
        new(
            ExchangePageId,
            RailIndex: 5,
            PersistedIndex: 6,
            "ExchangeTitle",
            "SettingsExchangeDesc",
            "source.exchange-server",
            "NavInkLibrary",
            "settings.exchange",
            [
                "ExchangeHint", "ExchangeAddress", "ExchangePort", "ExchangeLogin", "ExchangePassword",
                "ExchangeSignInMethod", "ExchangePairingCode", "ExchangeDetails", "ExchangeImportString",
                "ExchangeEnabled", "ExchangeAutoAcceptCasts", "ExchangeEnroll", "ExchangeChangePassword",
                "ExchangeDiagnose", "ExchangeForget", "ExchangeTrust", "ExchangeGuests",
                "ExchangeSettingsTitle", "ExchangeSettingsGroupAppearance", "ExchangeSettingsGroupPlayback",
                "ExchangeSettingsGroupInterface", "ExchangeSettingsSave", "ExchangeSettingsRead",
                "DriveTitle", "DriveSignIn", "DriveSignOut",
                "RemoteControlTitle", "RemoteListening", "RemoteOpen"
            ]),
        new(
            BroadcastPageId,
            RailIndex: 6,
            PersistedIndex: 7,
            "BroadcastTitle",
            "SettingsBroadcastDesc",
            "feature.live-broadcast",
            "NavInkPlayback",
            "settings.broadcast",
            [
                "BroadcastHint", "MediaExchange", "BroadcastGuestOnly", "BroadcastAllow", "BroadcastStartWithApp",
                "BroadcastOpenWindow", "BroadcastLanListening", "BroadcastLanPort", "BroadcastCap",
                "BroadcastQuality", "BroadcastSampleRate", "BroadcastMicChannels", "BroadcastMono",
                "BroadcastSoundChannels", "BroadcastBitrate", "BroadcastStereo",
                "BroadcastLinkPassword", "BroadcastLinkGenerated", "BroadcastLinkCustom", "BroadcastLinkNone",
                "BroadcastLinkRenew", "BroadcastLinkPasswordSave", "BroadcastLinkHint"
            ]),
        new(
            AboutPageId,
            RailIndex: 7,
            PersistedIndex: 5,
            "SettingsAbout",
            "SettingsAboutDesc",
            "app.info",
            "NavInkAbout",
            "settings.about",
            [
                "ProductName", "MainSubtitle", "VersionLabel", "AuthorLabel", "AuthorPage",
                "LicenceLabel", "Licence", "Documentation", "SourceCode", "Website",
                "AboutSupport", "AboutDownloads", "Privacy", "MediaExchange", "FastMediaSorterName",
                "DiagnosticsHeading", "SendLogs", "SendLogsTip", "SendLogsHint"
            ])
    ];

    private static readonly ConcurrentDictionary<string, Func<KitSettingsSession, PageContent>> Builders =
        new(StringComparer.Ordinal);

    private static readonly IReadOnlyDictionary<string, string> PageAliases = BuildAliases();

    static KitSettingsShell()
    {
        Register(GeneralPageId, KitSettingsGeneralPage.Build);
        Register(LibraryPageId, KitSettingsLibraryPage.Build);
        Register(PlaybackPageId, KitSettingsPlaybackPage.Build);
        Register(AudioPageId, KitSettingsAudioPage.Build);
        Register(FilesPageId, KitSettingsFilesPage.Build);
        Register(ExchangePageId, KitSettingsExchangePage.Build);
        Register(BroadcastPageId, KitSettingsBroadcastPage.Build);
        Register(AboutPageId, KitSettingsAboutPage.Build);
    }

    internal static bool IsOpen =>
        Application.Current?.Windows.OfType<KitWindow>()
            .Any(window => string.Equals(window.Spec.Id, WindowId, StringComparison.Ordinal)) == true;

    internal static void Register(string pageId, Func<KitSettingsSession, PageContent> builder)
    {
        ArgumentException.ThrowIfNullOrEmpty(pageId);
        ArgumentNullException.ThrowIfNull(builder);
        Builders[pageId] = builder;
    }

    internal static bool IsRegistered(string pageId) =>
        !string.IsNullOrEmpty(pageId) && Builders.ContainsKey(pageId);

    internal static string? PageIdForIndex(int? railIndex) =>
        railIndex is >= 0 and < 8 ? Pages[railIndex.Value].Id : null;

    internal static NavTree BuildNavTree(KitSettingsSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        var nodes = new NavEntry[Pages.Count];
        for (var i = 0; i < Pages.Count; i++)
        {
            var page = Pages[i];
            nodes[i] = new PageNode(page.Id, LocalizationService.Get(page.NameKey), page.Glyph)
            {
                IdentityInk = page.IdentityInk,
                Purpose = LocalizationService.Get(page.DescKey),
                HelpId = page.HelpId,
                Keywords = ResolveKeywords(page.KeywordKeys),
                Content = () => BuildPageContent(page, session)
            };
        }

        return new NavTree
        {
            Sections =
            [
                new NavSection("pages", string.Empty)
                {
                    Entries = nodes
                }
            ]
        };
    }

    internal static WindowSpec BuildSpec(KitSettingsSession session, string? initialPageId = null)
    {
        ArgumentNullException.ThrowIfNull(session);

        return new WindowSpec(WindowId, () => LocalizationService.Get("SettingsWindowTitle"), () => BuildNavTree(session))
        {
            Kind = WindowKind.Shell,
            Modal = true,
            Searchable = true,
            DefaultWidth = DefaultWidth,
            DefaultHeight = DefaultHeight,
            MinWidth = MinWidth,
            MinHeight = MinHeight,
            HelpSurface = WindowId,
            PlacementKey = WindowId,
            ContextKey = WindowId,
            FirstPage = string.IsNullOrEmpty(initialPageId) ? GeneralPageId : initialPageId,
            Aliases = PageAliases,
            StatusLine = session.CurrentStatusLine,
            MayClose = session.CanClose
        };
    }

    internal static void ShowModal(
        MainWindow owner,
        Func<ToolsAction, Window, Task> runAction,
        Func<TvScheduleIndex> tvSchedule,
        int? initialPageIndex = null,
        ExchangeConnectionString? exchangeConnection = null,
        bool focusExchangeSignIn = false)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var host = StreamsPlayerKitBootstrap.Ensure();
        var session = new KitSettingsSession(owner, runAction, tvSchedule, exchangeConnection, focusExchangeSignIn);
        var requestedPageId = PageIdForIndex(initialPageIndex);
        var spec = BuildSpec(session, requestedPageId);

        var window = new KitWindow(spec, host)
        {
            Owner = owner,
            ShowInTaskbar = false,
            Topmost = owner.Topmost
        };
        IDisposable? look = null;
        try
        {
            session.AttachWindow(window);
            look = KitSettingsLook.Attach(window);
            if (requestedPageId is not null)
            {
                window.Navigate(requestedPageId);
            }

            window.ShowDialog();
        }
        finally
        {
            look?.Dispose();
            session.Detach();
        }
    }

    private static PageContent BuildPageContent(KitSettingsPageDescriptor page, KitSettingsSession session) =>
        Builders.TryGetValue(page.Id, out var builder)
            ? builder(session)
            : BuildDefaultContent(page);

    private static SettingsPage BuildDefaultContent(KitSettingsPageDescriptor page)
    {
        var caption = LocalizationService.Get(page.NameKey);
        var description = LocalizationService.Get(page.DescKey);
        return new SettingsPage
        {
            Groups =
            [
                KitSettingsSession.Group(
                    page.Id + ".overview",
                    caption,
                    new InfoSetting(page.Id + ".overview.summary", caption)
                    {
                        Value = () => description,
                        Keywords = ResolveKeywords(page.KeywordKeys)
                    })
            ]
        };
    }

    private static string[] ResolveKeywords(string[] keywordKeys)
    {
        var resolved = new string[keywordKeys.Length];
        for (var i = 0; i < keywordKeys.Length; i++)
        {
            resolved[i] = LocalizationService.Get(keywordKeys[i]);
        }

        return resolved;
    }

    private static IReadOnlyDictionary<string, string> BuildAliases()
    {
        var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var page in Pages)
        {
            aliases[page.HelpId] = page.Id;
            aliases[page.RailIndex.ToString()] = page.Id;
            aliases["page" + page.PersistedIndex] = page.Id;
        }

        return aliases;
    }
}
