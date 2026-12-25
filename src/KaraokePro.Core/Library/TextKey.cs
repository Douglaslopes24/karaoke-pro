using System.Globalization;
using System.Text;

namespace KaraokePro.Core.Library;

public static class TextKey
{
    /// <summary>
    /// Chave para comparar e ordenar nomes: sem acentos, sem pontuação e em minúsculas.
    /// "Zezé Di Camargo &amp; Luciano" vira "zeze di camargo luciano".
    /// </summary>
    public static string Of(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var key = new StringBuilder(decomposed.Length);
        var pendingSpace = false;
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (!char.IsLetterOrDigit(c))
            {
                // Apóstrofo une ("D'água"); o resto separa.
                pendingSpace |= c is not ('\'' or '’' or '`');
                continue;
            }

            if (pendingSpace && key.Length > 0)
            {
                key.Append(' ');
            }

            pendingSpace = false;
            key.Append(char.ToLowerInvariant(c));
        }

        // Nome só com símbolos ("???"): melhor a chave crua do que nenhuma.
        return key.Length > 0 ? key.ToString() : text.Trim().ToLowerInvariant();
    }

    /// <summary>
    /// Chave de artista: além do resto, "&amp;", "e", "and" e "+" contam como a mesma ligação, então
    /// "Chitãozinho &amp; Xororó" e "Chitãozinho e Xororó" são um artista só.
    /// </summary>
    public static string OfArtist(string name)
    {
        var key = Of(name);
        var words = key.Split(' ');
        var kept = words.Where(w => w is not ("e" or "and")).ToArray();
        return kept.Length > 0 ? string.Join(' ', kept) : key;
    }

    /// <summary>Letra do índice alfabético: "a" a "z", ou "#" para números e símbolos.</summary>
    public static string Initial(string key) => key.Length > 0 && key[0] is >= 'a' and <= 'z' ? key[..1] : "#";
}
