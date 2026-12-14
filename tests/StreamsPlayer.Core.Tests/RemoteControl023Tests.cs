using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

// STRWIN-0403: REMOTE-CONTROL 0.23 / WINDOW.md 0.23 C1 exchange server name in state line,
// functions string/array compatibility, and 13-locale connected-to word parity.
// Not run between releases (RELEASE item).
public sealed class RemoteControl023Tests
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [Theory]
    [InlineData("exchange.example.net:9443", "exchange.example.net")]
    [InlineData("192.168.1.10:44022", "192.168.1.10")]
    [InlineData("[2001:db8::1]:9443", "2001:db8::1")]
    [InlineData("[::1]:44022", "::1")]
    [InlineData("[2001:db8::1]", "2001:db8::1")]
    [InlineData("2001:db8::1", "2001:db8::1")]
    [InlineData("exchange.example.net", "exchange.example.net")]
    [InlineData(" exchange.example.net:9443 ", "exchange.example.net")]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData(":9443", null)]
    [InlineData("[]:9443", null)]
    [InlineData(null, null)]
    public void ExtractExchangeServerHostStripsPortAndIpv6Brackets(string? raw, string? expected) =>
        Assert.Equal(expected, RemoteControlPanelModel.ExtractExchangeServerHost(raw));

    [Theory]
    [InlineData("""{"connected":true,"server":"exchange.example.net:9443","since":"2026-12-13T14:02:11Z","functions":"commands,share,schedules"}""", "exchange.example.net")]
    [InlineData("""{"connected":true,"server":"192.168.1.10:44022","since":"2026-12-13T14:02:11Z","functions":"commands"}""", "192.168.1.10")]
    [InlineData("""{"connected":true,"server":"[2001:db8::1]:9443","since":"2026-12-13T14:02:11Z","functions":"commands"}""", "2001:db8::1")]
    public void ParseStateProbeAndStateLineShowConnectedHostWithoutPortOrBrackets(string exchangeJson, string expectedHost)
    {
        using var statusDoc = JsonDocument.Parse("""{"activeSessions":1}""");
        using var exchangeDoc = JsonDocument.Parse(exchangeJson);

        var probe = RemoteControlPanelModel.ParseStateProbe(statusDoc.RootElement, exchangeDoc.RootElement, null);

        Assert.True(probe.IsRunning);
        Assert.True(probe.ExchangeConnected);
        Assert.Equal(expectedHost, probe.ExchangeServerHost);

        var line = FormatWithDictionary("en", probe);
        Assert.Equal($"Running · connected to {expectedHost}", line);
        Assert.DoesNotContain(":9443", line, StringComparison.Ordinal);
        Assert.DoesNotContain(":44022", line, StringComparison.Ordinal);
        Assert.DoesNotContain("[", line, StringComparison.Ordinal);
        Assert.DoesNotContain("]", line, StringComparison.Ordinal);
    }

    [Fact]
    public void ParseStateProbeAndStateLineHideServerWhenConnectedIsFalseOrEmptyServer()
    {
        using var statusDoc = JsonDocument.Parse("""{"activeSessions":0}""");
        using var disconnectedDoc = JsonDocument.Parse("""{"connected":false,"server":"exchange.example.net:9443","since":"","functions":"commands"}""");
        var disconnected = RemoteControlPanelModel.ParseStateProbe(statusDoc.RootElement, disconnectedDoc.RootElement, null);

        Assert.True(disconnected.IsRunning);
        Assert.False(disconnected.ExchangeConnected);
        Assert.Null(disconnected.ExchangeServerHost);
        Assert.Equal("Running", FormatWithDictionary("en", disconnected));

        using var emptyServerDoc = JsonDocument.Parse("""{"connected":true,"server":"","since":"2026-12-13T14:02:11Z","functions":"commands"}""");
        var emptyServer = RemoteControlPanelModel.ParseStateProbe(statusDoc.RootElement, emptyServerDoc.RootElement, null);

        Assert.True(emptyServer.ExchangeConnected);
        Assert.Null(emptyServer.ExchangeServerHost);
        Assert.Equal("Running", FormatWithDictionary("en", emptyServer));
    }

    [Theory]
    [InlineData("""{"accountConfigured":true,"state":"online","server":"exchange.example.net:9443","pendingRequests":0}""")]
    [InlineData("""{"connected":"true","server":"exchange.example.net:9443"}""")]
    [InlineData("""{"connected":null,"server":"exchange.example.net:9443"}""")]
    [InlineData("""{"connected":1,"server":"exchange.example.net:9443"}""")]
    public void ParseStateProbeAndStateLineSayNothingAboutServerWhenConnectedIsAbsentOrWrongType(string exchangeJson)
    {
        using var statusDoc = JsonDocument.Parse("""{"activeSessions":1}""");
        using var exchangeDoc = JsonDocument.Parse(exchangeJson);

        var probe = RemoteControlPanelModel.ParseStateProbe(statusDoc.RootElement, exchangeDoc.RootElement, null);

        Assert.True(probe.IsRunning);
        Assert.Null(probe.ExchangeConnected);
        Assert.Null(probe.ExchangeServerHost);
        Assert.Equal("Running", FormatWithDictionary("en", probe));
    }

    [Fact]
    public void ParseStateProbeReadsFunctionsAsCommaStringOrLegacyArray()
    {
        using var stringDoc = JsonDocument.Parse("""{"connected":true,"server":"exchange.example.net:9443","functions":"commands,share,schedules,notes-sync,unknown-token"}""");
        var fromString = RemoteControlPanelModel.ParseStateProbe(null, stringDoc.RootElement, null);

        Assert.True(fromString.IsRunning);
        Assert.Equal(["commands", "share", "schedules", "notes"], fromString.ExchangeFunctions);

        using var arrayDoc = JsonDocument.Parse("""{"connected":true,"server":"exchange.example.net:44022","functions":["receive","remote-control","unknown-future"]}""");
        var fromArray = RemoteControlPanelModel.ParseStateProbe(null, arrayDoc.RootElement, null);

        Assert.True(fromArray.IsRunning);
        Assert.Equal("exchange.example.net", fromArray.ExchangeServerHost);
        Assert.Equal(["receive", "commands"], fromArray.ExchangeFunctions);
    }

    [Fact]
    public void StateLineCapitalizesConnectedToOnlyWhenItBeginsTheLine()
    {
        var stateOnlyServer = new RemoteDeviceStateInfo(
            IsRunning: null,
            ActiveSessions: null,
            BatteryPercent: null,
            ScreenOn: null,
            Locked: null,
            VolumeLevel: null,
            Muted: null,
            KeepAwake: null,
            ExchangeConnected: true,
            ExchangeServerHost: "exchange.example.net",
            ExchangeFunctions: ["commands"]);

        Assert.Equal("Connected to exchange.example.net", FormatWithDictionary("en", stateOnlyServer));
        Assert.Equal("Подключено к exchange.example.net", FormatWithDictionary("ru", stateOnlyServer, "ru-RU"));
        Assert.Equal("Під'єднано до exchange.example.net", FormatWithDictionary("uk", stateOnlyServer, "uk-UA"));
    }

    [Fact]
    public void ConnectedToWordMatchesWindow023AcrossAllThirteenDictionaries()
    {
        var dictionaries = LocalizationDictionary.LoadAll();
        Assert.Equal(InterfaceLanguages.All.Count, dictionaries.Count);

        var byCode = dictionaries.ToDictionary(d => d.Code, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("connected to {0}", byCode["en"].Values["RemoteStateConnectedTo"]);
        Assert.Equal("подключено к {0}", byCode["ru"].Values["RemoteStateConnectedTo"]);
        Assert.Equal("під'єднано до {0}", byCode["uk"].Values["RemoteStateConnectedTo"]);

        foreach (var dict in dictionaries)
        {
            Assert.True(dict.Values.TryGetValue("RemoteStateConnectedTo", out var text), $"Missing RemoteStateConnectedTo in {dict.Code}");
            Assert.False(string.IsNullOrWhiteSpace(text), $"Empty RemoteStateConnectedTo in {dict.Code}");
            Assert.Equal([0], LocalizationDictionary.PlaceholderIndices(text));
            if (!string.Equals(dict.Code, "en", StringComparison.OrdinalIgnoreCase))
            {
                Assert.NotEqual("connected to {0}", text);
            }
        }
    }

    [Fact]
    public void TargetExchangeStatusStaysBackwardCompatibleInMinor()
    {
        var offline = AppExchangeCommands.Status("req-1", connected: false, server: null, connectedSince: null, functions: ["receive"]);
        Assert.False(offline.Data!["connected"]!.GetValue<bool>());
        Assert.Null(offline.Data["server"]);
        Assert.Null(offline.Data["since"]);
        var arr = Assert.IsType<JsonArray>(offline.Data["functions"]);
        Assert.Equal(["receive"], arr.Select(n => n!.GetValue<string>()));
    }

    private static string FormatWithDictionary(string code, RemoteDeviceStateInfo info, string? cultureName = null)
    {
        var values = LocalizationDictionary.Load(Path.Combine(LocalizationDictionary.Directory, $"Localization.{code}.xaml")).Values;
        var culture = cultureName is null ? Invariant : CultureInfo.GetCultureInfo(cultureName);
        return RemoteControlPanelModel.FormatDeviceState(
            info,
            key => values[key],
            (key, args) => LocalizedFormat.Apply(values[key], culture, args),
            culture);
    }
}
