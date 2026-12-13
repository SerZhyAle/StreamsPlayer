namespace StreamsPlayer.Core;

/// <summary>
/// SP-0087 / STRWIN-0239: the stream bank's <c>country</c> column reduced to an assigned ISO 3166-1 alpha-2
/// code via <see cref="CatalogFacetFolding"/>, or to nothing.
/// </summary>
public static class CatalogCountries
{
    /// <summary>The assigned two-letter code for a bank country value, or <c>null</c> when there is no honest one.</summary>
    public static string? ToCode(string? value) => CatalogFacetFolding.FoldCountry(value);

    /// <summary>
    /// The identity a country filter option and a row are compared by (contract: the uppercased ISO code).
    /// A value this class cannot resolve stays verbatim, trimmed, for user-authored rows; blank and the
    /// placeholder stay <c>null</c>.
    /// </summary>
    public static string? Normalize(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : ToCode(trimmed) ?? (IsPlaceholder(trimmed) ? null : trimmed);
    }

    private static bool IsPlaceholder(string trimmed) =>
        trimmed.Equals("XX", StringComparison.OrdinalIgnoreCase);
}
