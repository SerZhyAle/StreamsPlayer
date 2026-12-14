using System.Windows;
using StreamsPlayer.Core;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

public partial class AddStreamWindow : Window
{
    private readonly bool _isEdit;
    private string _streamUrl = string.Empty;
    private string _streamTitle = string.Empty;
    private MediaKind? _selectedMediaKind;
    private string? _metaCategory;
    private string? _metaTopic;
    private string? _metaLanguage;
    private string? _metaCountry;
    private string? _metaHomepage;
    private string? _metaProtocol;
    private string? _metaFormat;
    private string? _metaBitrate;
    private bool _metaIsLive = true;
    private readonly bool _showAdvanced = true;
    public string? TvgId { get; private set; }
    public StreamHttpHeaders? HttpHeaders { get; private set; }

    public AddStreamWindow(StreamChannel? channel = null)
    {
        if (channel is null)
        {
            return;
        }

        _isEdit = true;
        _streamUrl = channel.Url;
        _streamTitle = channel.Title;
        _selectedMediaKind = channel.MediaKind;
        _metaCategory = NullIfEmpty(channel.Category ?? string.Empty);
        _metaTopic = NullIfEmpty(channel.Topic ?? string.Empty);
        _metaLanguage = NullIfEmpty(channel.Language ?? string.Empty);
        _metaCountry = NullIfEmpty(channel.Country ?? string.Empty);
        _metaHomepage = NullIfEmpty(channel.Homepage ?? string.Empty);
        _metaProtocol = NullIfEmpty(channel.Protocol ?? string.Empty);
        _metaFormat = NullIfEmpty(channel.Format ?? string.Empty);
        _metaBitrate = NullIfEmpty(channel.Bitrate ?? string.Empty);
        // SP-0177: two states only. An unknown value reads as live unless the row is video, the one kind with
        // real on-demand addresses; a new row keeps the default, live.
        _metaIsLive = channel.IsLive ?? channel.MediaKind != MediaKind.Video;
        _showAdvanced = channel.FastMediaSorterBroadcast is null && channel.ResourceKey is null;
        TvgId = channel.TvgId;
        HttpHeaders = StreamHttpHeaders.ForChannel(channel);
    }

    public string StreamUrl => _streamUrl;
    public string StreamTitle => _streamTitle;

    /// <summary>Explicit media-kind override, or null to auto-classify from the URL.</summary>
    public MediaKind? SelectedMediaKind => _selectedMediaKind;

    public string? MetaCategory => _metaCategory;
    public string? MetaTopic => _metaTopic;
    public string? MetaLanguage => _metaLanguage;
    public string? MetaCountry => _metaCountry;
    public string? MetaHomepage => _metaHomepage;
    public string? MetaProtocol => _metaProtocol;
    public string? MetaFormat => _metaFormat;
    public string? MetaBitrate => _metaBitrate;
    public bool MetaIsLive => _metaIsLive;

    public new bool? ShowDialog()
    {
        try
        {
            var coreGroup = new SettingGroup("stream-core", string.Empty)
            {
                Collapsible = false,
                Rows =
                [
                    new TextSetting("url", LocalizationService.Get("StreamUrlLabel"))
                    {
                        LtrValue = true,
                        Read = () => _streamUrl
                    },
                    new TextSetting("title", LocalizationService.Get("TitleOptional"))
                    {
                        Read = () => _streamTitle
                    },
                    new ChoiceSetting("kind", LocalizationService.Get("FieldType"))
                    {
                        Choices = () =>
                        [
                            new ChoiceItem("auto", LocalizationService.Get("MediaKindAuto")),
                            new ChoiceItem("audio", LocalizationService.Get("AudioOption")),
                            new ChoiceItem("video", LocalizationService.Get("VideoOption")),
                            new ChoiceItem("rtsp", LocalizationService.Get("KindRtsp"))
                        ],
                        Read = () => KindToId(_selectedMediaKind)
                    },
                    new BoolSetting("live", LocalizationService.Get("LiveLabel"))
                    {
                        Read = () => _metaIsLive
                    }
                ]
            };

            var metaGroup = new SettingGroup("stream-meta", string.Empty)
            {
                Collapsible = false,
                Rows =
                [
                    new TextSetting("category", LocalizationService.Get("Category")) { Read = () => _metaCategory ?? string.Empty },
                    new TextSetting("topic", LocalizationService.Get("FieldTopic")) { Read = () => _metaTopic ?? string.Empty },
                    new TextSetting("language", LocalizationService.Get("Language")) { Read = () => _metaLanguage ?? string.Empty },
                    new TextSetting("country", LocalizationService.Get("Country")) { Read = () => _metaCountry ?? string.Empty },
                    new TextSetting("homepage", LocalizationService.Get("FieldHomepage")) { LtrValue = true, Read = () => _metaHomepage ?? string.Empty },
                    new TextSetting("protocol", LocalizationService.Get("FieldProtocol")) { LtrValue = true, Read = () => _metaProtocol ?? string.Empty },
                    new TextSetting("format", LocalizationService.Get("FieldFormat")) { LtrValue = true, Read = () => _metaFormat ?? string.Empty },
                    new TextSetting("bitrate", LocalizationService.Get("FieldBitrate")) { LtrValue = true, Read = () => _metaBitrate ?? string.Empty }
                ]
            };

            var advancedGroup = new SettingGroup("stream-advanced", LocalizationService.Get("PlaylistAdvanced"))
            {
                InitiallyOpen = false,
                Rows =
                [
                    new TextSetting("tvg-id", LocalizationService.Get("PlaylistGuideId")) { LtrValue = true, Read = () => TvgId ?? string.Empty },
                    new TextSetting("user-agent", LocalizationService.Get("PlaylistUserAgent")) { LtrValue = true, Read = () => HttpHeaders?.UserAgent ?? string.Empty },
                    new TextSetting("referrer", LocalizationService.Get("PlaylistReferrer")) { LtrValue = true, Read = () => HttpHeaders?.Referrer ?? string.Empty }
                ]
            };

            var spec = new EditorDialog(
                "add-stream",
                LocalizationService.Get(_isEdit ? "EditWindowTitle" : "AddWindowTitle"),
                _showAdvanced ? [coreGroup, metaGroup, advancedGroup] : [coreGroup, metaGroup],
                (draft, _) =>
                {
                    _streamUrl = draft.Get<string>("url") ?? string.Empty;
                    _streamTitle = draft.Get<string>("title") ?? string.Empty;
                    _selectedMediaKind = IdToKind(draft.Get<string>("kind"));
                    _metaIsLive = draft.Get<bool>("live");
                    _metaCategory = NullIfEmpty(draft.Get<string>("category") ?? string.Empty);
                    _metaTopic = NullIfEmpty(draft.Get<string>("topic") ?? string.Empty);
                    _metaLanguage = NullIfEmpty(draft.Get<string>("language") ?? string.Empty);
                    _metaCountry = NullIfEmpty(draft.Get<string>("country") ?? string.Empty);
                    _metaHomepage = NullIfEmpty(draft.Get<string>("homepage") ?? string.Empty);
                    _metaProtocol = NullIfEmpty(draft.Get<string>("protocol") ?? string.Empty);
                    _metaFormat = NullIfEmpty(draft.Get<string>("format") ?? string.Empty);
                    _metaBitrate = NullIfEmpty(draft.Get<string>("bitrate") ?? string.Empty);
                    if (_showAdvanced)
                    {
                        TvgId = NullIfEmpty(draft.Get<string>("tvg-id") ?? string.Empty);
                        HttpHeaders = StreamHttpHeaders.Create(draft.Get<string>("user-agent"), draft.Get<string>("referrer"));
                    }
                    return Task.FromResult(DraftResult.Applied);
                })
            {
                HelpSurface = "main",
                HelpAnchor = "e-more",
                Width = DialogWidth.Medium,
                Resizable = true,
                InitialFocus = "url",
                SaveCaption = LocalizationService.Get(_isEdit ? "Save" : "Add"),
                Commands =
                [
                    new EditorCommand("guide", LocalizationService.Get("Documentation"), _ =>
                    {
                        GuideHelp.Open(Owner, GuideSection.Add);
                        return Task.CompletedTask;
                    })
                    {
                        Glyph = "nav.open-external"
                    }
                ],
                Validate = draft =>
                {
                    var url = draft.Get<string>("url") ?? string.Empty;
                    if (!StreamMediaKindClassifier.IsLaunchable(url))
                    {
                        return DraftResult.Refused(LocalizationService.Get("InvalidUrl"), "url");
                    }

                    if (!_showAdvanced)
                    {
                        return DraftResult.Applied;
                    }

                    return ValidateHeader(draft.Get<string>("user-agent"), StreamHttpHeaders.MaximumUserAgentLength, "user-agent")
                        ?? ValidateHeader(draft.Get<string>("referrer"), StreamHttpHeaders.MaximumReferrerLength, "referrer")
                        ?? DraftResult.Applied;
                }
            };

            return KitDialogHelper.ShowDialog(Owner, spec).IsAffirmative;
        }
        finally
        {
            Close();
        }
    }

    private static DraftResult? ValidateHeader(string? value, int maximumLength, string field) =>
        value is not null && value.Trim(' ').Length > 0 && StreamHttpHeaders.Validate(value, maximumLength) is null
            ? DraftResult.Refused(LocalizationService.Format("PlaylistInvalidHeader", maximumLength), field)
            : null;

    private static string KindToId(MediaKind? kind) => kind switch
    {
        MediaKind.Audio => "audio",
        MediaKind.Video => "video",
        MediaKind.Rtsp => "rtsp",
        _ => "auto"
    };

    private static MediaKind? IdToKind(string? id) => id switch
    {
        "audio" => MediaKind.Audio,
        "video" => MediaKind.Video,
        "rtsp" => MediaKind.Rtsp,
        _ => null
    };

    private static string? NullIfEmpty(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        if (!StreamMediaKindClassifier.IsLaunchable(StreamUrl))
        {
            MessageBox.Show(this, LocalizationService.Get("InvalidUrl"), LocalizationService.Get("InvalidUrlTitle"));
            return;
        }

        DialogResult = true;
    }

    private void Guide_Click(object sender, RoutedEventArgs e) => GuideHelp.Open(this, GuideSection.Add);
}
