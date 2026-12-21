using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace UniNet.Application.Services;

public sealed partial class ProjectHubService
{
    private static string SearchPattern(string term)
    {
        // Both PostgreSQL and SQLite translate Regex.IsMatch to a database predicate,
        // so accent-insensitive matching happens before counting and pagination.
        var pattern = new StringBuilder("(?i)");
        foreach (var character in term.Normalize(NormalizationForm.FormD).ToLowerInvariant())
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
            pattern.Append(character switch
            {
                'a' => "[aàáạảãâầấậẩẫăằắặẳẵ]",
                'e' => "[eèéẹẻẽêềếệểễ]",
                'i' => "[iìíịỉĩ]",
                'o' => "[oòóọỏõôồốộổỗơờớợởỡ]",
                'u' => "[uùúụủũưừứựửữ]",
                'y' => "[yỳýỵỷỹ]",
                'd' or 'đ' => "[dđ]",
                _ => Regex.Escape(character.ToString())
            });
            if (char.IsLetter(character)) pattern.Append("[\u0300-\u036f]*");
        }
        return pattern.ToString();
    }
}
