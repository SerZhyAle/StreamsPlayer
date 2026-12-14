using System.Globalization;
using System.Reflection;
using System.Text;

namespace StreamsPlayer.Core;

/// <summary>
/// STREAM-BANK 2.13 rule 14 (item O, item W, item AC): canonical closed-set folding for the
/// <c>language</c> and <c>country</c> columns using the contract owner's exported TSV tables.
/// Never reads OS regional or locale tables.
/// </summary>
public static class CatalogFacetFolding
{
    internal const string LanguageVocabularyResource = "facet-language-vocabulary.tsv";
    internal const string LanguageAliasesResource = "facet-language-aliases.tsv";
    internal const string CountryAssignedResource = "facet-country-assigned.tsv";
    internal const string CountryAliasesResource = "facet-country-aliases.tsv";
    internal const string CountryNamesResource = "facet-country-names.tsv";

    private static readonly char[] PieceSeparators = [',', ';', '/', '|'];
    private static readonly char[] TokenPunctuation = ['(', ')', ':', '.', '#', '[', ']', '"', '\'', '!', '?'];

    private static readonly Lazy<CatalogFacetTables> DefaultTables =
        new(LoadEmbeddedTables, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Folds a catalog <c>language</c> cell to canonical comma-separated English names, or <c>null</c> when blank.</summary>
    public static string? FoldLanguage(string? raw) => DefaultTables.Value.FoldLanguage(raw);

    /// <summary>Folds a catalog <c>country</c> cell to an assigned ISO 3166-1 alpha-2 code, or <c>null</c>.</summary>
    public static string? FoldCountry(string? raw) => DefaultTables.Value.FoldCountry(raw);

    /// <summary>
    /// Facet values for filtering and dropdown population: catalog-origin rows fold canonically, while
    /// <see cref="SourceOrigin.Manual"/> and <see cref="SourceOrigin.Imported"/> rows preserve user values verbatim.
    /// </summary>
    public static IReadOnlyList<string> CanonicalLanguagesForFilter(string? raw, SourceOrigin origin)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        if (origin is SourceOrigin.Manual or SourceOrigin.Imported)
        {
            return raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        }

        var folded = FoldLanguage(raw);
        return folded is null ? [] : folded.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>
    /// Facet country identifier for filtering and dropdown population: catalog-origin rows fold strictly to
    /// assigned ISO 3166-1 alpha-2 codes; user-authored rows keep <see cref="CatalogCountries.Normalize"/> fallback.
    /// </summary>
    public static string? CanonicalCountryForFilter(string? raw, SourceOrigin origin) =>
        origin is SourceOrigin.Manual or SourceOrigin.Imported
            ? CatalogCountries.Normalize(raw)
            : FoldCountry(raw);

    /// <summary>
    /// Remaps a previously persisted language filter choice when it matches an alias or non-canonical spelling
    /// of a canonical option present in <paramref name="availableOptions"/>.
    /// </summary>
    public static string? RemapLanguageFilterSelection(string? saved, IEnumerable<string> availableOptions)
    {
        if (string.IsNullOrWhiteSpace(saved))
        {
            return null;
        }

        var options = availableOptions as IReadOnlyList<string> ?? availableOptions.ToList();
        var direct = options.FirstOrDefault(option => option.Equals(saved, StringComparison.OrdinalIgnoreCase));
        if (direct is not null)
        {
            return direct;
        }

        // A name the tables do not know is the person's own (a manual or imported row): the catalog's "english" default
        // for an unreadable cell would silently move their filter to another language.
        var folded = DefaultTables.Value.FoldKnownLanguage(saved);
        if (folded is not null && !folded.Contains(',', StringComparison.Ordinal))
        {
            var mapped = options.FirstOrDefault(option => option.Equals(folded, StringComparison.OrdinalIgnoreCase));
            if (mapped is not null)
            {
                return mapped;
            }
        }

        return saved;
    }

    internal static CatalogFacetTables CreateTablesFromText(
        string languageVocabularyTsv,
        string languageAliasesTsv,
        string countryAssignedTsv,
        string countryAliasesTsv,
        string countryNamesTsv) =>
        CatalogFacetTables.Parse(
            languageVocabularyTsv,
            languageAliasesTsv,
            countryAssignedTsv,
            countryAliasesTsv,
            countryNamesTsv);

    private static CatalogFacetTables LoadEmbeddedTables()
    {
        var assembly = Assembly.GetExecutingAssembly();
        return CatalogFacetTables.Parse(
            ReadResource(assembly, LanguageVocabularyResource),
            ReadResource(assembly, LanguageAliasesResource),
            ReadResource(assembly, CountryAssignedResource),
            ReadResource(assembly, CountryAliasesResource),
            ReadResource(assembly, CountryNamesResource));
    }

    private static string ReadResource(Assembly assembly, string name)
    {
        using var stream = assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Embedded resource '{name}' is missing from StreamsPlayer.Core.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    internal sealed class CatalogFacetTables
    {
        private readonly Dictionary<string, string[]> _languages;
        private readonly HashSet<string> _assignedCountries;
        private readonly Dictionary<string, string> _countryNames;

        private CatalogFacetTables(
            Dictionary<string, string[]> languages,
            HashSet<string> assignedCountries,
            Dictionary<string, string> countryNames)
        {
            _languages = languages;
            _assignedCountries = assignedCountries;
            _countryNames = countryNames;
        }

        internal static CatalogFacetTables Parse(
            string languageVocabularyTsv,
            string languageAliasesTsv,
            string countryAssignedTsv,
            string countryAliasesTsv,
            string countryNamesTsv)
        {
            var languages = new Dictionary<string, string[]>(StringComparer.Ordinal);
            foreach (var columns in ReadTsvRows(languageVocabularyTsv))
            {
                if (columns.Length == 0)
                {
                    continue;
                }

                var canonical = NormalizeWhitespaceAndDash(columns[0]).ToLowerInvariant();
                if (canonical.Length == 0)
                {
                    continue;
                }

                string[] target = [canonical];
                AddLanguageKey(languages, canonical, target);

                if (columns.Length > 1 && !string.IsNullOrWhiteSpace(columns[1]))
                {
                    AddLanguageKey(languages, columns[1].Trim().ToLowerInvariant(), target);
                }

                if (columns.Length > 2 && !string.IsNullOrWhiteSpace(columns[2]))
                {
                    foreach (var code in columns[2].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                    {
                        AddLanguageKey(languages, code.ToLowerInvariant(), target);
                    }
                }

                if (columns.Length > 3 && !string.IsNullOrWhiteSpace(columns[3]))
                {
                    AddLanguageKey(languages, columns[3].Trim().ToLowerInvariant(), target);
                }
            }

            foreach (var columns in ReadTsvRows(languageAliasesTsv))
            {
                if (columns.Length < 2)
                {
                    continue;
                }

                var alias = NormalizeWhitespaceAndDash(columns[0]).ToLowerInvariant();
                var targets = columns[1]
                    .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                    .Select(item => NormalizeWhitespaceAndDash(item).ToLowerInvariant())
                    .Where(item => item.Length > 0)
                    .ToArray();
                if (alias.Length == 0 || targets.Length == 0)
                {
                    continue;
                }

                AddLanguageKey(languages, alias, targets);
            }

            var assigned = new HashSet<string>(StringComparer.Ordinal);
            foreach (var columns in ReadTsvRows(countryAssignedTsv))
            {
                if (columns.Length > 0 && columns[0].Trim().Length == 2)
                {
                    assigned.Add(columns[0].Trim().ToUpperInvariant());
                }
            }

            var countryNames = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var columns in ReadTsvRows(countryNamesTsv))
            {
                if (columns.Length < 2)
                {
                    continue;
                }

                var code = columns[1].Trim().ToUpperInvariant();
                if (assigned.Contains(code))
                {
                    AddCountryKey(countryNames, columns[0], code, overwrite: false);
                }
            }

            foreach (var columns in ReadTsvRows(countryAliasesTsv))
            {
                if (columns.Length < 2)
                {
                    continue;
                }

                var code = columns[1].Trim().ToUpperInvariant();
                if (assigned.Contains(code))
                {
                    AddCountryKey(countryNames, columns[0], code, overwrite: true);
                }
            }

            return new CatalogFacetTables(languages, assigned, countryNames);
        }

        internal string? FoldCountry(string? raw)
        {
            var trimmed = raw?.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                return null;
            }

            if (trimmed.Length == 2 && char.IsAsciiLetter(trimmed[0]) && char.IsAsciiLetter(trimmed[1]))
            {
                var upper = trimmed.ToUpperInvariant();
                if (_assignedCountries.Contains(upper))
                {
                    return upper;
                }
            }

            var exact = NormalizeWhitespaceAndDash(trimmed).ToLowerInvariant();
            if (_countryNames.TryGetValue(exact, out var code))
            {
                return code;
            }

            var folded = FoldLatinDiacritics(exact);
            return _countryNames.TryGetValue(folded, out code) ? code : null;
        }

        internal string? FoldLanguage(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)
                || raw.Split(PieceSeparators, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Length == 0)
            {
                return null;
            }

            return FoldKnownLanguage(raw) ?? "english";
        }

        /// <summary>The canonical names found in <paramref name="raw"/>, or <c>null</c> when the tables know none of its words.</summary>
        internal string? FoldKnownLanguage(string raw)
        {
            var pieces = raw.Split(PieceSeparators, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var results = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (var piece in pieces)
            {
                var cleaned = NormalizeWhitespaceAndDash(piece).Trim(TokenPunctuation).Trim();
                if (cleaned.Length == 0)
                {
                    continue;
                }

                if (TryResolveLanguage(cleaned, allowShortCodes: true, out var wholeMatch))
                {
                    AddMatches(results, seen, wholeMatch);
                    continue;
                }

                var tokens = TokenizePiece(cleaned);
                var allowShortCodes = tokens.Count == 1;
                for (var index = 0; index < tokens.Count;)
                {
                    var matched = false;
                    var maxWindow = Math.Min(3, tokens.Count - index);
                    for (var width = maxWindow; width >= 1; width--)
                    {
                        var candidate = width == 1
                            ? tokens[index]
                            : string.Join(' ', tokens.GetRange(index, width));
                        if (TryResolveLanguage(candidate, allowShortCodes || width > 1, out var match))
                        {
                            AddMatches(results, seen, match);
                            index += width;
                            matched = true;
                            break;
                        }
                    }

                    if (matched)
                    {
                        continue;
                    }

                    var single = tokens[index];
                    if (single.Contains('-', StringComparison.Ordinal))
                    {
                        foreach (var sub in single.Split('-', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                        {
                            if (TryResolveLanguage(sub, allowShortCodes: false, out var subMatch))
                            {
                                AddMatches(results, seen, subMatch);
                            }
                        }
                    }

                    index++;
                }
            }

            return results.Count > 0 ? string.Join(",", results) : null;
        }

        private bool TryResolveLanguage(string value, bool allowShortCodes, out string[] matches)
        {
            var exact = NormalizeWhitespaceAndDash(value).ToLowerInvariant();
            if (!allowShortCodes && IsTwoAsciiLetters(exact))
            {
                matches = [];
                return false;
            }

            if (_languages.TryGetValue(exact, out matches!))
            {
                return true;
            }

            var folded = FoldLatinDiacritics(exact);
            if (!allowShortCodes && IsTwoAsciiLetters(folded))
            {
                matches = [];
                return false;
            }

            return _languages.TryGetValue(folded, out matches!);
        }

        private static bool IsTwoAsciiLetters(string value) =>
            value.Length == 2 && char.IsAsciiLetter(value[0]) && char.IsAsciiLetter(value[1]);

        private static void AddMatches(List<string> results, HashSet<string> seen, string[] matches)
        {
            foreach (var item in matches)
            {
                if (seen.Add(item))
                {
                    results.Add(item);
                }
            }
        }

        private static List<string> TokenizePiece(string piece)
        {
            var tokens = new List<string>();
            var current = new StringBuilder();
            foreach (var ch in piece)
            {
                if (char.IsWhiteSpace(ch) || TokenPunctuation.Contains(ch))
                {
                    if (current.Length > 0)
                    {
                        var token = current.ToString().Trim('-');
                        if (token.Length > 0)
                        {
                            tokens.Add(token);
                        }
                        current.Clear();
                    }
                }
                else
                {
                    current.Append(ch);
                }
            }

            if (current.Length > 0)
            {
                var token = current.ToString().Trim('-');
                if (token.Length > 0)
                {
                    tokens.Add(token);
                }
            }

            return tokens;
        }

        private static IEnumerable<string[]> ReadTsvRows(string text)
        {
            var headerSkipped = false;
            using var reader = new StringReader(text);
            while (reader.ReadLine() is { } line)
            {
                if (line.Length == 0 || line[0] == '#')
                {
                    continue;
                }

                if (!headerSkipped)
                {
                    headerSkipped = true;
                    continue;
                }

                yield return line.Split('\t');
            }
        }

        private static void AddLanguageKey(Dictionary<string, string[]> target, string key, string[] value)
        {
            target.TryAdd(key, value);
            var folded = FoldLatinDiacritics(key);
            if (!string.Equals(folded, key, StringComparison.Ordinal))
            {
                target.TryAdd(folded, value);
            }
        }

        private static void AddCountryKey(Dictionary<string, string> target, string rawKey, string code, bool overwrite)
        {
            var exact = NormalizeWhitespaceAndDash(rawKey).ToLowerInvariant();
            if (exact.Length == 0)
            {
                return;
            }

            if (overwrite)
            {
                target[exact] = code;
            }
            else
            {
                target.TryAdd(exact, code);
            }

            var folded = FoldLatinDiacritics(exact);
            if (!string.Equals(folded, exact, StringComparison.Ordinal))
            {
                if (overwrite)
                {
                    target[folded] = code;
                }
                else
                {
                    target.TryAdd(folded, code);
                }
            }
        }

        private static string NormalizeWhitespaceAndDash(string value)
        {
            var builder = new StringBuilder(value.Length);
            var inSpace = false;
            foreach (var raw in value.Trim())
            {
                var ch = raw is >= '\u2010' and <= '\u2015' or '\u2212' ? '-' : raw;
                if (char.IsWhiteSpace(ch))
                {
                    if (!inSpace)
                    {
                        builder.Append(' ');
                        inSpace = true;
                    }
                }
                else
                {
                    builder.Append(ch);
                    inSpace = false;
                }
            }

            return builder.ToString();
        }

        // Only strip combining diacritics on Latin base letters so Cyrillic (e.g. й), Arabic, Hebrew,
        // Hindi, and Thai combining marks keep their exact identity.
        private static string FoldLatinDiacritics(string value)
        {
            var decomposed = value.Normalize(NormalizationForm.FormD);
            var builder = new StringBuilder(decomposed.Length);
            var lastBaseIsLatin = false;
            foreach (var ch in decomposed)
            {
                var category = CharUnicodeInfo.GetUnicodeCategory(ch);
                if (category == UnicodeCategory.NonSpacingMark)
                {
                    if (lastBaseIsLatin)
                    {
                        continue;
                    }

                    builder.Append(ch);
                    continue;
                }

                lastBaseIsLatin = ch is >= 'a' and <= 'z' or >= 'A' and <= 'Z';
                builder.Append(ch);
            }

            return builder.ToString().Normalize(NormalizationForm.FormC);
        }
    }
}

/// <summary>
/// Per-catalog memoisation cache for <see cref="CatalogFacetFolding.CanonicalLanguagesForFilter"/>
/// and <see cref="CatalogFacetFolding.CanonicalCountryForFilter"/> so repeated facet builds and
/// debounced filter passes fold each distinct raw cell once per catalog version (STRWIN-0386 S13-4, S14-6).
/// </summary>
public sealed class CatalogFacetFoldCache
{
    private readonly Dictionary<string, IReadOnlyList<string>> _catalogLanguages = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<string>> _userLanguages = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _catalogCountries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _userCountries = new(StringComparer.Ordinal);

    public int LanguageFoldCount { get; private set; }

    public int CountryFoldCount { get; private set; }

    public IReadOnlyList<string> Languages(string? raw, SourceOrigin origin)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        var bucket = IsUserOrigin(origin) ? _userLanguages : _catalogLanguages;
        if (bucket.TryGetValue(raw, out var cached))
        {
            return cached;
        }

        var folded = CatalogFacetFolding.CanonicalLanguagesForFilter(raw, origin);
        bucket[raw] = folded;
        LanguageFoldCount++;
        return folded;
    }

    public string? Country(string? raw, SourceOrigin origin)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var bucket = IsUserOrigin(origin) ? _userCountries : _catalogCountries;
        if (bucket.TryGetValue(raw, out var cached))
        {
            return cached;
        }

        var folded = CatalogFacetFolding.CanonicalCountryForFilter(raw, origin);
        bucket[raw] = folded;
        CountryFoldCount++;
        return folded;
    }

    public void Clear()
    {
        _catalogLanguages.Clear();
        _userLanguages.Clear();
        _catalogCountries.Clear();
        _userCountries.Clear();
        LanguageFoldCount = 0;
        CountryFoldCount = 0;
    }

    private static bool IsUserOrigin(SourceOrigin origin) =>
        origin is SourceOrigin.Manual or SourceOrigin.Imported;
}
