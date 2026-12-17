using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// SP-0218 / SP-0231: this product as an adopter of <c>BUTTONS</c> 2.4 - every command button carries a
/// semantic glyph or is a declared text link, dismissing answers (Cancel/Close) use neutral treatment,
/// affirmative answers keep state.ok glyphs on neutral control faces, destructive answers use defined
/// danger faces with >= 4.5:1 text contrast, and dialog answer rows place Cancel before affirmative/destructive.
/// </summary>
public sealed class AnswerButtonConformanceTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly Regex StaticKey = new(@"\{StaticResource\s+(?<key>[\w.\-]+)\s*\}", RegexOptions.Compiled);

    // Windows the product draws that are not modal answer dialogs: the primary/companion windows
    // and the verification component showcase.
    private static readonly HashSet<string> NotDialogs = new(StringComparer.OrdinalIgnoreCase)
    {
        "MainWindow.xaml", "PlayerWindow.xaml", "CompactPanelWindow.xaml", "UiShowcaseWindow.xaml"
    };

    [Fact]
    public void TheAnswerHuesAndDangerStatesReachTheContractsContrastFigures()
    {
        var palette = IconographyConformanceTests.Palette();
        var problems = new List<string>();
        for (var theme = 0; theme < 2; theme++)
        {
            var name = theme == 0 ? "light" : "dark";
            // BUTTONS 2.4 section 3 rule 5 & 6: affirmative dialog glyphs use state.ok on neutral control faces.
            foreach (var face in new[] { "ControlBrush", "ControlHoverBrush", "ControlPressedBrush" })
            {
                var glyph = IconographyConformanceTests.Contrast(palette["SuccessBrush"][theme], palette[face][theme]);
                var caption = IconographyConformanceTests.Contrast(palette["TextBrush"][theme], palette[face][theme]);
                if (glyph < 3.0) problems.Add($"SuccessBrush glyph on {face} ({name}): {glyph:0.00}:1");
                if (caption < 4.5) problems.Add($"TextBrush caption on {face} ({name}): {caption:0.00}:1");
            }

            // Destructive confirmation acting button: DangerTextBrush on normal, hover and pressed faces.
            foreach (var dangerFace in new[] { "DangerBrush", "DangerHoverBrush", "DangerPressedBrush" })
            {
                var ink = IconographyConformanceTests.Contrast(palette["DangerTextBrush"][theme], palette[dangerFace][theme]);
                if (ink < 4.5) problems.Add($"DangerTextBrush on {dangerFace} ({name}): {ink:0.00}:1");
            }

            foreach (var surface in new[] { "WindowBackground", "SurfaceBrush", "ControlBrush" })
            {
                var edge = IconographyConformanceTests.Contrast(palette["DangerBrush"][theme], palette[surface][theme]);
                if (edge < 3.0) problems.Add($"DangerBrush face on {surface} ({name}): {edge:0.00}:1");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void NonDestructiveAnswerFacesUseNeutralControlBrushesWithNoDecorativeTint()
    {
        var themeSource = Assert.Single(AppSourceFile.LoadAll("ThemeService.cs")).Text;
        Assert.DoesNotContain("AnswerTint", themeSource, StringComparison.Ordinal);
        Assert.DoesNotContain("AnswerAffirm", themeSource, StringComparison.Ordinal);
        Assert.DoesNotContain("AnswerDismiss", themeSource, StringComparison.Ordinal);

        var app = AppSourceFile.LoadAll("App.xaml").Single().Text;
        Assert.DoesNotContain("AnswerAffirm", app, StringComparison.Ordinal);
        Assert.DoesNotContain("AnswerDismiss", app, StringComparison.Ordinal);

        var document = XDocument.Parse(app);
        foreach (var key in new[] { "DismissAnswerGlyphButton", "DismissUntintedAnswerGlyphButton" })
        {
            var style = document.Descendants().Single(e =>
                e.Name.LocalName == "Style" && e.Attribute(Xaml + "Key")?.Value == key);
            var fg = style.Elements().FirstOrDefault(e => e.Name.LocalName == "Setter" && e.Attribute("Property")?.Value == "Foreground");
            Assert.Equal("{DynamicResource TextBrush}", fg?.Attribute("Value")?.Value);
        }
    }

    [Fact]
    public void EveryCommandButtonCarriesAGlyphOrIsADeclaredTextLink()
    {
        var styles = Styles();
        var problems = new List<string>();
        foreach (var file in AppSourceFile.LoadAll("*.xaml").Where(f => !f.Name.StartsWith("Localization.", StringComparison.Ordinal)
                     && f.Name is not "App.xaml" and not "Glyphs.xaml"))
        {
            var document = XDocument.Parse(file.Text);
            foreach (var button in document.Descendants().Where(e => e.Name.LocalName == "Button"))
            {
                var name = button.Attribute(Xaml + "Name")?.Value ?? button.Attribute("Content")?.Value ?? "(unnamed)";
                if (TextPresets.Contains(name))
                {
                    // A sibling set draws a glyph on every member or on none (ICON-RENDER 0.25 section 25).
                    if (HasGlyph(button, styles)) problems.Add($"{file.Name}: {name} draws a glyph in a text-only set");
                    continue;
                }

                if (HasGlyph(button, styles) || IsDeclaredLink(button)) continue;
                problems.Add($"{file.Name}: {name} has neither a glyph style nor a declared reason");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void EveryNoActionExitOfADialogIsDrawnAsNeutralAnswerAndPrecedesAffirmativeOrDestructive()
    {
        var problems = new List<string>();
        foreach (var file in AppSourceFile.LoadAll("*.xaml").Where(f => !f.Name.StartsWith("Localization.", StringComparison.Ordinal)
                     && f.Name is not "App.xaml" and not "Glyphs.xaml" && !NotDialogs.Contains(f.Name)))
        {
            var document = XDocument.Parse(file.Text);
            var buttons = document.Descendants().Where(e => e.Name.LocalName == "Button").ToList();
            foreach (var button in buttons)
            {
                var key = StyleKey(button) ?? "";
                var label = button.Attribute(Xaml + "Name")?.Value ?? button.Attribute("Content")?.Value ?? "(unnamed)";
                if (button.Attribute("IsCancel")?.Value == "True" && !Regex.IsMatch(key, @"^(Cancel|Close)(Untinted)?AnswerGlyphButton$"))
                {
                    problems.Add($"{file.Name}: {label} is the no-action exit and is drawn with {key}");
                }

                if (button.Attribute("IsDefault")?.Value == "True"
                    && !key.EndsWith("AnswerGlyphButton", StringComparison.Ordinal)
                    && !(button.Attribute("Background")?.Value.Contains("AccentBrush", StringComparison.Ordinal) ?? false)
                    && !Regex.IsMatch(key, @"^(Cancel|Close)"))
                {
                    problems.Add($"{file.Name}: {label} holds Enter and is neither an answer nor an accent fill");
                }
            }

            // BUTTONS 2.4 section 4 rule 4: Cancel precedes Apply / final affirmative / destructive in reading order.
            var cancel = buttons.FirstOrDefault(b => b.Attribute("IsCancel")?.Value == "True");
            var acting = buttons.FirstOrDefault(b => b.Attribute("IsDefault")?.Value == "True" && b != cancel);
            if (cancel is not null && acting is not null && buttons.IndexOf(cancel) > buttons.IndexOf(acting))
            {
                problems.Add($"{file.Name}: IsDefault answer precedes IsCancel answer.");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void ADialogThatCanShowAnIrreversibleActDrawsItsDismissingAnswerWithNeutralUntintedStyle()
    {
        var problems = new List<string>();
        foreach (var file in AppSourceFile.LoadAll("*.cs").Where(f => f.Text.Contains("DeleteAnswerGlyphButton", StringComparison.Ordinal)))
        {
            var xaml = file.Name.Replace(".xaml.cs", ".xaml", StringComparison.Ordinal);
            var window = AppSourceFile.LoadAll("*.xaml").Single(f => f.Name == xaml);
            var cancel = XDocument.Parse(window.Text).Descendants()
                .Single(e => e.Name.LocalName == "Button" && e.Attribute("IsCancel")?.Value == "True");
            if (StyleKey(cancel) != "CancelUntintedAnswerGlyphButton")
            {
                problems.Add($"{xaml}: its no-action exit is {StyleKey(cancel)} beside an irreversible act");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void KitDialogAnswersPreserveNeutralDismissalAndSafeDestructiveDefaults()
    {
        var problems = new List<string>();
        var destructiveDialogs = 0;
        var cancelDefaulted = new HashSet<string>(StringComparer.Ordinal);
        var deferred = new List<string>();

        foreach (var file in AppSourceFile.LoadAll("*.cs"))
        {
            foreach (Match block in Regex.Matches(file.Masked, @"\[[^\[\]]*new\s+DialogAnswer\s*\([^\[\]]*\]"))
            {
                if (!block.Value.Contains("AnswerRole.Destructive", StringComparison.Ordinal))
                {
                    continue;
                }

                destructiveDialogs++;
                var answers = Regex.Matches(block.Value, @"new\s+DialogAnswer\s*\([^;]*?(?=(?:,\s*new\s+DialogAnswer\b|\]))");
                var cancelIndex = -1;
                var cancelDefaultIndex = -1;
                var affirmativeDefault = false;
                var destructiveIndex = -1;

                for (var index = 0; index < answers.Count; index++)
                {
                    var answer = answers[index].Value;
                    if (answer.Contains("AnswerRole.Cancel", StringComparison.Ordinal))
                    {
                        cancelIndex = index;
                        if (answer.Contains("IsDefault = true", StringComparison.Ordinal))
                        {
                            cancelDefaultIndex = index;
                        }
                    }

                    if (answer.Contains("AnswerRole.Affirmative", StringComparison.Ordinal)
                        && answer.Contains("IsDefault = true", StringComparison.Ordinal))
                    {
                        affirmativeDefault = true;
                    }

                    if (answer.Contains("AnswerRole.Destructive", StringComparison.Ordinal))
                    {
                        destructiveIndex = index;
                        if (answer.Contains("IsDefault = true", StringComparison.Ordinal))
                        {
                            problems.Add($"{file.Name}:{file.LineAt(block.Index)}: destructive DialogAnswer sets IsDefault = true.");
                        }
                    }
                }

                var dialog = DialogIdBefore(file, block.Index);
                if (ChoicesThatConfirmSeparately.TryGetValue(dialog, out var confirmation))
                {
                    // Not a confirmation: the default is the harmless choice, and the destructive one asks again.
                    deferred.Add(confirmation);
                    if (!affirmativeDefault || cancelIndex < 0 || cancelIndex > destructiveIndex)
                    {
                        problems.Add($"{file.Name}:{file.LineAt(block.Index)}: {dialog} needs Cancel before the destructive choice and an affirmative default.");
                    }
                }
                else if (cancelDefaultIndex < 0 || destructiveIndex < 0 || cancelDefaultIndex > destructiveIndex)
                {
                    problems.Add($"{file.Name}:{file.LineAt(block.Index)}: destructive DialogAnswer is not preceded by an IsDefault AnswerRole.Cancel answer.");
                }
                else
                {
                    cancelDefaulted.Add(dialog);
                }
            }
        }

        Assert.True(destructiveDialogs >= 2, $"Only {destructiveDialogs} destructive DialogAnswer dialogs were found.");
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));

        // Every declared choice still has its own confirmation with Cancel the default, and the code still asks it.
        Assert.Equal(ChoicesThatConfirmSeparately.Count, deferred.Count);
        Assert.All(deferred, confirmation => Assert.Contains(confirmation, cancelDefaulted));
        var restore = Assert.Single(AppSourceFile.LoadAll("MainWindow.LibraryBackup.cs")).Masked;
        Assert.Matches(@"mode == LibraryBackupRestoreMode\.Replace &&\s*!ConfirmReplaceRestore\(", restore);
    }

    // STREAM-LIBRARY-BACKUP rule 20: the restore preview has Merge chosen at first; Replace only opens the
    // confirmation named here, where Cancel is the default.
    private static readonly Dictionary<string, string> ChoicesThatConfirmSeparately = new(StringComparer.Ordinal)
    {
        ["library-backup-restore-preview"] = "library-backup-replace-confirm"
    };

    // A dialog's id is the first literal of the nearest dialog construction above its answers.
    private static string DialogIdBefore(AppSourceFile file, int offset)
    {
        var opened = Regex.Matches(file.Masked[..offset], @"new\s+\w*Dialog\s*\(").LastOrDefault();
        return opened is null
            ? string.Empty
            : file.Literals.Where(literal => literal.Key > opened.Index && literal.Key < offset)
                .OrderBy(literal => literal.Key).Select(literal => literal.Value).FirstOrDefault() ?? string.Empty;
    }

    private static Dictionary<string, (string? BasedOn, bool SetsGlyph)> Styles()
    {
        var styles = new Dictionary<string, (string?, bool)>(StringComparer.Ordinal);
        foreach (var file in AppSourceFile.LoadAll("*.xaml").Where(f => !f.Name.StartsWith("Localization.", StringComparison.Ordinal)))
        {
            foreach (var style in XDocument.Parse(file.Text).Descendants().Where(e => e.Name.LocalName == "Style"))
            {
                var key = style.Attribute(Xaml + "Key")?.Value;
                if (key is null) continue;
                var basedOn = StaticKey.Match(style.Attribute("BasedOn")?.Value ?? "");
                var setsGlyph = style.Elements().Any(e => e.Name.LocalName == "Setter"
                    && e.Attribute("Property")?.Value == "local:Glyph.Geometry");
                styles[key] = (basedOn.Success ? basedOn.Groups["key"].Value : null, setsGlyph);
            }
        }

        return styles;
    }

    private static string? StyleKey(XElement button)
    {
        var attribute = StaticKey.Match(button.Attribute("Style")?.Value ?? "");
        return attribute.Success ? attribute.Groups["key"].Value : null;
    }

    private static string? EffectiveStyleKey(XElement button)
    {
        var key = StyleKey(button);
        if (key is not null)
        {
            return key;
        }

        var inline = button.Elements().FirstOrDefault(e => e.Name.LocalName == "Button.Style")?.Elements()
            .FirstOrDefault(e => e.Name.LocalName == "Style");
        var basedOn = inline is null ? null : StaticKey.Match(inline.Attribute("BasedOn")?.Value ?? "");
        return basedOn is { Success: true } ? basedOn.Groups["key"].Value : null;
    }

    private static bool HasGlyph(XElement button, Dictionary<string, (string? BasedOn, bool SetsGlyph)> styles)
    {
        if (button.Descendants().Any(e => e.Name.LocalName == "Path"
                && (e.Attribute("Data")?.Value.Contains("StaticResource Icon.", StringComparison.Ordinal) ?? false)))
        {
            return true;
        }

        var key = EffectiveStyleKey(button);
        for (var depth = 0; key is not null && depth < 8; depth++)
        {
            if (!styles.TryGetValue(key, out var style)) return false;
            if (style.SetsGlyph) return true;
            key = style.BasedOn;
        }

        return false;
    }

    // The two words that switch the view of the External control window, and the two of the TV guide, are tabs, not
    // commands: none of them performs anything.
    private static readonly string[] ViewSwitches =
        ["ViewControlButton", "ViewThisButton", "SelectedChannelButton", "PinnedChannelsButton"];

    // The whole-table operations of the External control access table are text actions that name a level
    // (BUTTONS 2.5 section 2 rule 1); no icon-vocabulary meaning covers "safe only" or "ask about everything", so the
    // set draws none. Recorded in docs/UI_PROFILE.md section 4.
    private static readonly string[] TextPresets =
        ["BulkNoneButton", "BulkSafeButton", "BulkAskButton", "BulkAlwaysButton", "BulkCopyButton"];

    private static bool IsDeclaredLink(XElement button) =>
        StyleKey(button) == "SettingsLinkButton"
        || ViewSwitches.Contains(button.Attribute(Xaml + "Name")?.Value)
        || EffectiveStyleKey(button) == "SectionHeaderButtonStyle";
}
