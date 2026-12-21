using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace UniNet.Application.Common;

public static class VietnameseSearch
{
    public static string Pattern(string term, bool exact = false)
    {
        // Both PostgreSQL and SQLite translate Regex.IsMatch to a database predicate,
        // so accent-insensitive matching happens before counting and pagination.
        // Explicit case variants also work when Npgsql prepends PostgreSQL regex flags.
        var pattern = new StringBuilder(exact ? "^" : "");
        foreach (var character in term.Normalize(NormalizationForm.FormD).ToLowerInvariant())
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
            var variants = character switch
            {
                'a' => "aàáạảãâầấậẩẫăằắặẳẵ",
                'e' => "eèéẹẻẽêềếệểễ",
                'i' => "iìíịỉĩ",
                'o' => "oòóọỏõôồốộổỗơờớợởỡ",
                'u' => "uùúụủũưừứựửữ",
                'y' => "yỳýỵỷỹ",
                'd' or 'đ' => "dđ",
                _ => character.ToString()
            };
            if (char.IsLetter(character))
                pattern.Append('[').Append(variants).Append(variants.ToUpperInvariant()).Append(']').Append("[\u0300-\u036f]*");
            else pattern.Append(Regex.Escape(variants));
        }
        if (exact) pattern.Append('$');
        return pattern.ToString();
    }
}
