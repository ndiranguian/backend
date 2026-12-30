using System.Text.RegularExpressions;

namespace DrinkApp.Api.Services;

public static class Phone
{
    private static readonly Regex Pattern = new(@"^(?:\+?254|0)([17]\d{8})$", RegexOptions.Compiled);

    // Returns +254XXXXXXXXX, or null when the number is not a valid Kenyan mobile number.
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var cleaned = Regex.Replace(input, @"[\s-]+", "");
        var m = Pattern.Match(cleaned);
        return m.Success ? "+254" + m.Groups[1].Value : null;
    }
}
