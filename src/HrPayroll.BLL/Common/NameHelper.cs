using System.Globalization;
using System.Text;

namespace HrPayroll.BLL.Common;

public static class NameHelper
{
    public static bool IsEnglish => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en";

    /// <summary>Picks the English name when the UI is English and one exists, otherwise the Arabic name.</summary>
    public static string Pick(string ar, string? en) =>
        IsEnglish && !string.IsNullOrWhiteSpace(en) ? en! : ar;

    /// <summary>
    /// Normalizes Arabic/Latin text so Excel headers and names compare reliably:
    /// trims and collapses spaces, unifies alef, yeh and teh-marbuta forms, drops tatweel and diacritics.
    /// </summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var sb = new StringBuilder(text.Length);
        var lastWasSpace = false;
        foreach (var ch in text.Trim())
        {
            var c = ch switch
            {
                'أ' or 'إ' or 'آ' => 'ا',
                'ى' => 'ي',
                'ة' => 'ه',
                _ => ch
            };
            if (c == 'ـ' || (c >= 'ً' && c <= 'ٟ')) continue;   // tatweel and diacritics
            if (char.IsWhiteSpace(c))
            {
                if (!lastWasSpace) sb.Append(' ');
                lastWasSpace = true;
                continue;
            }
            lastWasSpace = false;
            sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }
}
