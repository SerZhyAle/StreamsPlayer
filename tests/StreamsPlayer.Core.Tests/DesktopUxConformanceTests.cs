using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// SP-0109 / SP-0188: <c>APP-SETTINGS</c> and <c>APP-BEHAVIOUR</c> conformance rules for the unified
/// settings surface. Values apply on touch; irreversible operations sit behind explicit buttons with
/// confirmations; Close is the sole exit and is mapped to Escape.
/// </summary>
public sealed class DesktopUxConformanceTests
{
    [Fact]
    public void TheSettingsWindowNamesOnlyDeclaredHandlersAndAttachesNoIrreversibleActionToValueControls()
    {
        var session = AppSourceFile.LoadAll("KitSettingsSession.cs").Single();
        foreach (var helper in new[] { "BoolRow(", "ChoiceRow(", "TextRow(" })
        {
            var start = session.Text.IndexOf(helper, StringComparison.Ordinal);
            Assert.True(start >= 0, $"KitSettingsSession.cs no longer declares {helper}.");
            var end = session.Text.IndexOf(";", start, StringComparison.Ordinal);
            Assert.Contains("Apply = ApplyMode.AtOnce", session.Text[start..end], StringComparison.Ordinal);
        }

        var pages = AppSourceFile.LoadAll("KitSettings*Page*.cs");
        Assert.NotEmpty(pages);
        var irreversibleTokens = new[]
        {
            "ToolsAction.DeleteDownloaded",
            "ToolsAction.DeleteImportedCatalog",
            "ToolsAction.ClearBroadcastDatabase",
            "ToolsAction.RemoveTvSchedule",
            "ToolsAction.RemoveVideoComponents",
            "ForgetExchangeAsync",
            "DriveSignOutAsync"
        };

        var foundIrreversible = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in pages)
        {
            foreach (Match valueStart in Regex.Matches(file.Masked, @"\b(?:AsyncBoolRow|BoolRow|AsyncChoiceRow|ChoiceRow|TextRow)\s*\("))
            {
                var valueCall = BalancedCall(file.Masked, valueStart.Index + valueStart.Length - 1);
                foreach (var token in irreversibleTokens)
                {
                    Assert.DoesNotContain(token, valueCall, StringComparison.Ordinal);
                }
            }

            foreach (var token in irreversibleTokens)
            {
                if (!file.Text.Contains(token, StringComparison.Ordinal))
                {
                    continue;
                }

                foundIrreversible.Add(token);
                var matchedDestructive = false;
                foreach (Match cmdStart in Regex.Matches(file.Text, @"(?:ToolsActionRow|ToolsActionCommand|KitSettingsSession\.Command)\s*\("))
                {
                    var call = BalancedCall(file.Text, cmdStart.Index + cmdStart.Length - 1);
                    if (call.Contains(token, StringComparison.Ordinal))
                    {
                        Assert.Contains("CommandRank.Destructive", call, StringComparison.Ordinal);
                        matchedDestructive = true;
                        break;
                    }
                }

                Assert.True(matchedDestructive, $"{file.Name}: {token} is not inside a ToolsActionRow/Command.");
            }
        }

        Assert.Equal(irreversibleTokens.Length, foundIrreversible.Count);
    }

    private static string BalancedCall(string text, int openParen)
    {
        var depth = 0;
        for (var i = openParen; i < text.Length; i++)
        {
            if (text[i] == '(') depth++;
            else if (text[i] == ')' && --depth == 0) return text[openParen..(i + 1)];
        }

        throw new InvalidOperationException("Unbalanced call parentheses.");
    }

    [Fact]
    public void TheSettingsWindowMapsEscapeAndHasNoSaveOrCancel()
    {
        var shell = AppSourceFile.LoadAll("KitSettingsShell.cs").Single().Text;
        // APP-BEHAVIOUR rule 1 / APP-SETTINGS rule 4: KitWindow (WindowKind.Shell) maps Escape to close and delegates close guard via MayClose.
        Assert.Contains("Kind = WindowKind.Shell", shell, StringComparison.Ordinal);
        Assert.Contains("MayClose = session.CanClose", shell, StringComparison.Ordinal);

        // SP-0188: Save and Cancel are eliminated; all reversible settings apply immediately on touch.
        foreach (var file in AppSourceFile.LoadAll("KitSettings*.cs"))
        {
            Assert.DoesNotContain("Save_Click", file.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("Cancel_Click", file.Text, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// SP-0191: <c>APP-SETTINGS</c> rule 2, read statically - About is the last destination of the
    /// settings navigation, in the same place in every language.
    /// </summary>
    [Fact]
    public void TheSettingsNavigationEndsWithAbout()
    {
        var shell = AppSourceFile.LoadAll("KitSettingsShell.cs").Single().Text;
        var pages = Regex.Matches(shell, @"RailIndex:\s*\d+,\s*PersistedIndex:\s*\d+,\s*""(?<key>[^""]+)""")
            .Select(match => match.Groups["key"].Value)
            .ToList();

        Assert.True(pages.Count >= 8, "The kit settings navigation has fewer than 8 pages.");
        Assert.Equal("SettingsAbout", pages.Last());
        Assert.Equal(pages.Count, pages.Distinct(StringComparer.Ordinal).Count());
    }

    /// <summary>
    /// SP-0211 / SP-0231 (<c>UI-SIZING</c> 1.5): the settings window uses kit metrics from <c>UiProfileService</c>
    /// and carries no inline <c>Hyperlink</c>.
    /// </summary>
    [Fact]
    public void TheSettingsWindowSetsThePointerHitTargetFloorAndHasNoInlineLinks()
    {
        var host = AppSourceFile.LoadAll("StreamsPlayerKitHost.cs").Single().Text;
        Assert.Contains("KitMetrics.ForProfile(Profile, UiProfileService.Current.Scale, UiProfileService.TextScale)", host, StringComparison.Ordinal);

        var application = XDocument.Parse(Assert.Single(AppSourceFile.LoadAll("App.xaml")).Text, LoadOptions.SetLineInfo);
        var setsTarget = application.Descendants()
            .Where(style => style.Name.LocalName == "Style" && style.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))?.Value == "SettingsLinkButton")
            .SelectMany(element => element.Descendants())
            .Any(setter => setter.Name.LocalName == "Setter"
                && setter.Attribute("Property")?.Value == "MinHeight"
                && setter.Attribute("Value")?.Value == "{DynamicResource UiTargetHeight}");
        Assert.True(setsTarget, "The settings link button does not set MinHeight from UiTargetHeight.");

        foreach (var file in AppSourceFile.LoadAll("KitSettings*.cs"))
        {
            Assert.DoesNotContain("new Hyperlink", file.Masked, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// SP-0191: every collapsible settings group carries a stable internal ID (<c>WINDOWS-UI</c>
    /// section 3.3) - the key the group's expansion and the page viewport are remembered by.
    /// </summary>
    [Fact]
    public void EverySettingsGroupHasAStableUniqueId()
    {
        var ids = new List<string>();
        foreach (var file in AppSourceFile.LoadAll("KitSettings*Page*.cs"))
        {
            foreach (Match match in Regex.Matches(file.Text, @"KitSettingsSession\.(?:Static)?Group\(\s*""(?<id>[^""]+)"""))
            {
                ids.Add(match.Groups["id"].Value);
            }

            foreach (Match match in Regex.Matches(file.Text, @"new\(\s*""(?<id>(?:library\.exchange\.details|exchange\.guests))"""))
            {
                ids.Add(match.Groups["id"].Value);
            }

            foreach (Match match in Regex.Matches(file.Text, @"BuildFolderGroup\([\s\S]*?""(?<id>files\.[^""]+)"""))
            {
                ids.Add(match.Groups["id"].Value);
            }
        }

        Assert.True(ids.Count >= 20, $"Only {ids.Count} kit settings group IDs were found.");
        Assert.DoesNotContain(ids, string.IsNullOrEmpty);
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
    }

    /// <summary>
    /// SP-0191: kit settings pages declare rows via <c>KitSettingsSession</c> model helpers
    /// (<c>SettingRow</c> aligned in <c>Sza.UiKit</c>), leaving zero legacy <c>ValueRow</c> grids.
    /// </summary>
    [Fact]
    public void EveryValueRowPutsItsEditorInTheTrailingColumn()
    {
        var kitRows = AppSourceFile.LoadAll("KitSettings*Page*.cs")
            .Sum(file => Regex.Matches(file.Masked, @"\b(?:AsyncBoolRow|BoolRow|AsyncChoiceRow|ChoiceRow|TextRow|InfoRow|ActionRow)\s*\(").Count);
        Assert.True(kitRows >= 60, $"Only {kitRows} kit setting rows were found.");

        foreach (var xaml in AppSourceFile.LoadAll("*.xaml").Where(file => file.Name != "App.xaml"))
        {
            Assert.DoesNotContain("Style=\"{StaticResource ValueRow}\"", xaml.Text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void NoExceptionTextReachesTheUser()
    {
        var problems = new List<string>();
        var found = 0;

        foreach (var file in AppSourceFile.LoadAll("*.cs"))
        {
            found += MessageLeaks(file, problems);
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        // A scan that matched nothing would pass loudest exactly when it had stopped working. The floor is
        // the log calls that carry an exception's text today.
        Assert.True(found >= 10, $"Only {found} exception-text uses were found in the application sources.");
    }

    [Fact]
    public void TheLeakScanCatchesAMessageBoxAndPassesAMultiLineLogCall()
    {
        const string source = """
            class Sample
            {
                void Leak(Exception exception)
                {
                    MessageBox.Show(owner,
                        exception.Message, title);
                }

                void Logged(Exception ex)
                {
                    // exception.Message in a comment is not a use
                    log.Event(
                        "FALLBACK",
                        $"what={what}",
                        $"err={ex.Message}");
                    var key = ex.Message.Contains("CSV") ? "a" : "b";
                    SetStatus(Format("Failed", $"{ex.Message}"));
                }
            }
            """;
        var problems = new List<string>();

        var found = MessageLeaks(AppSourceFile.Parse("Sample.cs", source), problems);

        Assert.Equal(4, found);
        Assert.Equal(2, problems.Count);
        Assert.Contains(problems, problem => problem.StartsWith("Sample.cs:6:", StringComparison.Ordinal));
        Assert.Contains(problems, problem => problem.StartsWith("Sample.cs:17:", StringComparison.Ordinal));
    }

    private static readonly Regex MessageUse = new(@"\b\w+\??\.Message\b", RegexOptions.Compiled);

    // A logging call opens the statement: `_log.Event(`, `log.Error(`, `_logNoise.Observe(`.
    private static readonly Regex LogCall = new(@"\b_?log\w*\.\w+\s*\(", RegexOptions.Compiled);

    /// <summary>
    /// Reports every use of an exception's <c>Message</c> that is neither inside a logging statement nor a
    /// <c>.Contains(</c> test that only chooses a localized key.
    /// </summary>
    /// <remarks>
    /// Matched on the raw text, because an interpolation hole is code but the masked text blanks it with the
    /// rest of the string. The statement is found on the masked text, where a brace inside a string can no
    /// longer pose as a block boundary, and a match whose line is a comment is skipped.
    /// </remarks>
    private static int MessageLeaks(AppSourceFile file, List<string> problems)
    {
        var found = 0;
        foreach (Match match in MessageUse.Matches(file.Text))
        {
            if (IsInCommentLine(file.Text, match.Index))
            {
                continue;
            }

            found++;
            var after = file.Text.AsSpan(match.Index + match.Length);
            if (after.StartsWith(".Contains(", StringComparison.Ordinal) ||
                after.StartsWith("?.Contains(", StringComparison.Ordinal))
            {
                continue;
            }

            var start = file.Masked.LastIndexOfAny([';', '{', '}'], match.Index) + 1;
            if (LogCall.IsMatch(file.Masked[start..match.Index]) || IsNotShown(file, file.Masked[start..match.Index]))
            {
                continue;
            }

            problems.Add(
                $"{file.Name}:{file.LineAt(match.Index)}: {match.Value} is used outside a log call. The user is " +
                "told a cause and an action (FailureCauseText); the exception's own text goes to the log.");
        }

        return found;
    }

    /// <summary>
    /// The two uses that reach no person: the maintainer's help capture writes its failure into the capture folder's
    /// <c>error.txt</c>, and the engine's own log line is classified, never displayed.
    /// </summary>
    private static bool IsNotShown(AppSourceFile file, string statement) =>
        file.Name == "HelpWindowCapture.cs" && statement.Contains("writer.WriteLine(", StringComparison.Ordinal)
        || file.Name == "LibVlcVideoBackend.cs"
            && statement.Contains("EngineFailureTrail.IsCertificateRefusal(", StringComparison.Ordinal);

    private static bool IsInCommentLine(string text, int offset)
    {
        var lineStart = text.LastIndexOf('\n', Math.Max(0, offset - 1)) + 1;
        var leading = text.AsSpan(lineStart, offset - lineStart).TrimStart();
        return leading.StartsWith("//", StringComparison.Ordinal) || leading.StartsWith("*", StringComparison.Ordinal);
    }

    private static readonly Regex DynamicResourceKey = new(@"^\{DynamicResource\s+([A-Za-z0-9_.-]+)\}$", RegexOptions.Compiled);

    /// <summary>
    /// STRWIN-0408: <c>APP-BEHAVIOUR</c> rule 2 static longest-language check for fixed-size
    /// (<c>ResizeMode="NoResize"</c> without <c>SizeToContent</c>) windows across all 13 shipped locales.
    /// </summary>
    [Fact]
    public void FixedSizeWindowsFitLongestShippedLanguageLabels()
    {
        var dictionaries = LocalizationDictionary.LoadAll();
        Assert.True(dictionaries.Count >= 13, $"Expected at least 13 dictionaries, found {dictionaries.Count}.");

        var xamlFiles = AppSourceFile.LoadAll("*.xaml")
            .Where(file => !file.Name.StartsWith("Localization.", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var fixedWindowsChecked = 0;
        var problems = new List<string>();

        foreach (var file in xamlFiles)
        {
            XDocument doc;
            try
            {
                doc = XDocument.Parse(file.Text);
            }
            catch (XmlException)
            {
                continue;
            }

            var root = doc.Root;
            if (root is null || root.Name.LocalName != "Window")
            {
                continue;
            }

            if (!string.Equals((string?)root.Attribute("ResizeMode"), "NoResize", StringComparison.Ordinal))
            {
                continue;
            }

            var sizeToContent = (string?)root.Attribute("SizeToContent");
            if (string.Equals(sizeToContent, "Height", StringComparison.Ordinal) ||
                string.Equals(sizeToContent, "WidthAndHeight", StringComparison.Ordinal))
            {
                continue;
            }

            if (!double.TryParse((string?)root.Attribute("Width"), NumberStyles.Float, CultureInfo.InvariantCulture, out var width) ||
                !double.TryParse((string?)root.Attribute("Height"), NumberStyles.Float, CultureInfo.InvariantCulture, out var height))
            {
                continue;
            }

            fixedWindowsChecked++;
            var contentWidth = Math.Max(120.0, width - 36.0);
            var estimatedTextHeight = 0.0;

            foreach (var element in root.Descendants())
            {
                var localName = element.Name.LocalName;
                if (localName == "TextBlock")
                {
                    var textAttr = (string?)element.Attribute("Text");
                    var match = textAttr is not null ? DynamicResourceKey.Match(textAttr.Trim()) : Match.Empty;
                    if (!match.Success)
                    {
                        continue;
                    }

                    var key = match.Groups[1].Value;
                    var (longestLocale, longestText) = LongestLocalizedValue(dictionaries, key);
                    var wraps = string.Equals((string?)element.Attribute("TextWrapping"), "Wrap", StringComparison.Ordinal);

                    if (longestText.Length > 20 && !wraps)
                    {
                        problems.Add(
                            $"{file.Name}: TextBlock key '{key}' is {longestText.Length} chars in '{longestLocale}' " +
                            "without TextWrapping=\"Wrap\" (APP-BEHAVIOUR rule 2).");
                    }

                    var inNarrowColumn = element.Attribute("Grid.ColumnSpan") is null &&
                                         element.Parent?.Elements().Any(e => e.Name.LocalName == "Grid.ColumnDefinitions") == true;
                    var effectiveWidth = inNarrowColumn ? contentWidth * 0.38 : contentWidth;
                    var lines = Math.Max(1, (int)Math.Ceiling((longestText.Length * 7.5) / effectiveWidth));
                    estimatedTextHeight += lines * 19.0 + 8.0;
                }
                else if (localName is "Button" or "LinkButton")
                {
                    var contentAttr = (string?)element.Attribute("Content");
                    var match = contentAttr is not null ? DynamicResourceKey.Match(contentAttr.Trim()) : Match.Empty;
                    if (!match.Success)
                    {
                        continue;
                    }

                    var key = match.Groups[1].Value;
                    var (longestLocale, longestText) = LongestLocalizedValue(dictionaries, key);
                    var estimatedButtonWidth = longestText.Length * 7.5 + 44.0;
                    if (estimatedButtonWidth > contentWidth)
                    {
                        problems.Add(
                            $"{file.Name}: {localName} key '{key}' ({longestText.Length} chars in '{longestLocale}') " +
                            $"exceeds dialog width {contentWidth:0} DIPs.");
                    }
                }
            }

            // Title bar (~32 DIPs) + vertical margins (36 DIPs) + action row (~44 DIPs).
            var availableHeight = height - 112.0;
            if (estimatedTextHeight > availableHeight)
            {
                problems.Add(
                    $"{file.Name}: estimated worst-case localized text height ({estimatedTextHeight:0} DIPs) " +
                    $"exceeds available height ({availableHeight:0} DIPs) of fixed Height={height:0}.");
            }
        }

        Assert.True(fixedWindowsChecked >= 4, $"Expected at least 4 fixed-size windows, inspected {fixedWindowsChecked}.");
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    private static (string Locale, string Value) LongestLocalizedValue(
        IReadOnlyList<LocalizationDictionary> dictionaries,
        string key)
    {
        var bestLocale = "en";
        var bestValue = string.Empty;
        foreach (var dictionary in dictionaries)
        {
            if (dictionary.Values.TryGetValue(key, out var value) && value.Length > bestValue.Length)
            {
                bestLocale = dictionary.Code;
                bestValue = value;
            }
        }

        return (bestLocale, bestValue);
    }
}
