using System.Text.RegularExpressions;

namespace NoPlate.Api.Helpers;

public static partial class PlateHelper
{
    /// <summary>"tn 09 ab-5678" -> "TN09AB5678" (used for every comparison and search).</summary>
    public static string Normalize(string? plate) =>
        string.IsNullOrWhiteSpace(plate) ? "" : NonAlnum().Replace(plate, "").ToUpperInvariant();

    /// <summary>Display form: upper-case, single spaces, e.g. "TN 09 AB 5678" (spacing of the input is kept).</summary>
    public static string Display(string? plate) =>
        string.IsNullOrWhiteSpace(plate) ? "" : Spaces().Replace(plate.Trim().ToUpperInvariant(), " ");

    /// <summary>
    /// Indian plate (loose): 2 letters state code + 1-2 digits + 0-3 letters + 1-4 digits, e.g. TN09AB5678, KA05MJ7782, DL1CAB1234.
    /// Also accepts BH-series (22BH1234AA). Anything else is treated as "not a readable plate".
    /// </summary>
    public static bool LooksLikePlate(string normalized) =>
        normalized.Length is >= 6 and <= 12 && Loose().IsMatch(normalized);

    /// <summary>Formats TN09AB5678 as "TN 09 AB 5678" when it matches the common pattern, otherwise returns the display form.</summary>
    public static string Pretty(string normalized)
    {
        var m = Common().Match(normalized);
        return m.Success ? $"{m.Groups[1].Value} {m.Groups[2].Value} {m.Groups[3].Value} {m.Groups[4].Value}".Replace("  ", " ") : normalized;
    }

    [GeneratedRegex("[^A-Za-z0-9]")] private static partial Regex NonAlnum();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"^([A-Z]{2})(\d{1,2})([A-Z]{0,3})(\d{1,4})$")] private static partial Regex Common();
    [GeneratedRegex(@"^(?:[A-Z]{2}\d{1,2}[A-Z]{0,3}\d{1,4}|\d{2}BH\d{4}[A-Z]{1,2})$")] private static partial Regex Loose();
}
