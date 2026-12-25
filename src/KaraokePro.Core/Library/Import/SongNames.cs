using System.Globalization;
using System.Text.RegularExpressions;

namespace KaraokePro.Core.Library.Import;

/// <summary>Como os arquivos de uma pasta são nomeados.</summary>
public enum NameOrder
{
    /// <summary>Descobre pela pasta: o lado que se repete é o do artista.</summary>
    Auto,
    ArtistFirst,
    TitleFirst,
}

public sealed record NameParts(string? Artist, string Title);

/// <summary>Tira título e artista de nomes de arquivo e limpa o que os sites de karaokê acrescentam.</summary>
public static partial class SongNames
{
    private static readonly CultureInfo Portuguese = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly HashSet<string> SmallWords = ["a", "à", "ao", "as", "às", "com", "da", "das", "de", "do", "dos", "e", "em", "na", "nas", "no", "nos", "o", "os", "para", "por", "pra", "que", "se", "um", "uma", "and", "in", "of", "the", "to"];

    private static readonly Dictionary<string, string> KnownGenres = new[]
    {
        "Sertanejo", "Sertanejo Universitário", "MPB", "Samba", "Pagode", "Forró", "Axé", "Bossa Nova", "Rock", "Rock Nacional", "Pop",
        "Pop Rock", "Funk", "Gospel", "Brega", "Arrocha", "Piseiro", "Reggae", "Rap", "Hip Hop", "Eletrônica", "Infantil", "Romântica",
        "Internacional", "Nacional", "Jovem Guarda", "Marchinha", "Carnaval", "Natal", "Country", "Blues", "Jazz", "Soul", "Disco",
        "Flashback", "Anos 60", "Anos 70", "Anos 80", "Anos 90", "Anos 2000", "Trilha Sonora", "Folclore", "Religiosa", "Bolero",
    }.ToDictionary(g => TextKey.Of(g));

    [GeneratedRegex(@"\s*[\(\[\{][^()\[\]{}]*\b(karaok[eê]|play\s?back|instrumental|official|oficial|v[ií]deo\s?(clipe|oficial|clip)|lyrics?|com\s+letra|legendad[oa]|hd|full\s?hd|4k|1080p|720p|480p|mp3\+?g?|cdg|cd\+g|midi?)\b[^()\[\]{}]*[\)\]\}]", RegexOptions.IgnoreCase)]
    private static partial Regex BracketNoise();

    [GeneratedRegex(@"(^\s*(karaok[eê]|play\s?back)(\s+(hd|vers[aã]o|version|de|com))?\s*[-–:|_]*\s+)|(\s*[-–:|]*\s*\b((vers[aã]o\s+)?(karaok[eê]|play\s?back)(\s+(version|vers[aã]o|hd|oficial|com\s+letra))*|video\s?ok[eê]|cd\+g|mp3\+g)\s*$)", RegexOptions.IgnoreCase)]
    private static partial Regex EdgeNoise();

    [GeneratedRegex(@"^([A-Z]{1,6}[\s_-]?\d{2,7}([\s_-]\d{1,3})?|\d{4,7}([\s_-]\d{1,3})?)$")]
    private static partial Regex DiscCode();

    [GeneratedRegex(@"^\s*(\d{1,3}\s*[.\-_)]+\s*|0\d{1,2}\s+)(?=\S)")]
    private static partial Regex TrackNumber();

    [GeneratedRegex(@"\s+[-–—]\s+|\s*[–—]\s*")]
    private static partial Regex Separator();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"(https?:|www\.|\.com|\.net|\.org|\.br\b|^\s*(faixa|track|audio\s?track|pista|untitled|sem\s+t[ií]tulo|unknown|desconhecid[oa]|artista\s+desconhecido|v[aá]rios(\s+artistas)?|various(\s+artists)?)\s*\d*\s*$)", RegexOptions.IgnoreCase)]
    private static partial Regex UselessTag();

    /// <summary>"Evidências (Karaokê HD)" vira "Evidências".</summary>
    public static string Clean(string text)
    {
        var clean = text.Replace('_', ' ');
        clean = BracketNoise().Replace(clean, "");
        // Duas vezes: "Karaokê - Evidências Karaokê".
        clean = EdgeNoise().Replace(EdgeNoise().Replace(clean, ""), "");
        clean = Spaces().Replace(clean, " ").Trim(' ', '-', '–', '|', '.', '_');
        return clean.Length == 0 ? Spaces().Replace(text.Replace('_', ' '), " ").Trim() : clean;
    }

    /// <summary>Etiquetas como "Faixa 3" ou o endereço de um site não servem de título nem de artista.</summary>
    public static bool IsUsable(string? tag) => !string.IsNullOrWhiteSpace(tag) && !UselessTag().IsMatch(tag) && tag.Any(char.IsLetterOrDigit);

    public static NameParts FromFileName(string stem, NameOrder order)
    {
        var parts = Split(stem);
        if (parts.Count == 1)
        {
            return new NameParts(null, FixCase(parts[0]));
        }

        var isTitleFirst = order == NameOrder.TitleFirst;
        return isTitleFirst
            ? new NameParts(FixCase(parts[^1]), FixCase(string.Join(" - ", parts[..^1])))
            : new NameParts(FixCase(parts[0]), FixCase(string.Join(" - ", parts[1..])));
    }

    /// <summary>
    /// Metade dos arquivos do mundo é "Artista - Título" e a outra metade é "Título - Artista". Numa
    /// mesma pasta, o lado que se repete (ou que tem o nome da pasta) é o do artista.
    /// </summary>
    public static NameOrder GuessOrder(IEnumerable<string> stems, string folderName)
    {
        var pairs = stems.Select(Split).Where(p => p.Count >= 2).Select(p => (First: TextKey.OfArtist(p[0]), Last: TextKey.OfArtist(p[^1]))).ToList();
        if (pairs.Count == 0)
        {
            return NameOrder.ArtistFirst;
        }

        var folder = TextKey.OfArtist(folderName);
        var byFolder = pairs.Count(p => p.Last == folder) - pairs.Count(p => p.First == folder);
        if (byFolder != 0)
        {
            return byFolder > 0 ? NameOrder.TitleFirst : NameOrder.ArtistFirst;
        }

        var repeatedFirst = pairs.Count - pairs.Select(p => p.First).Distinct().Count();
        var repeatedLast = pairs.Count - pairs.Select(p => p.Last).Distinct().Count();
        return repeatedLast > repeatedFirst ? NameOrder.TitleFirst : NameOrder.ArtistFirst;
    }

    /// <summary>O gênero das etiquetas ou, na falta dele, o nome da pasta quando ela é um gênero conhecido.</summary>
    public static string? Genre(string? tag, IEnumerable<string> folderNames)
    {
        if (IsUsable(tag))
        {
            var key = TextKey.Of(tag!);
            if (key is not ("karaoke" or "other" or "outros" or "outro" or "genero desconhecido" or "misc" or "playback"))
            {
                return KnownGenres.GetValueOrDefault(key) ?? tag!.Trim();
            }
        }

        return folderNames.Select(f => KnownGenres.GetValueOrDefault(TextKey.Of(f))).FirstOrDefault(g => g is not null);
    }

    private static List<string> Split(string stem)
    {
        var text = stem.Contains(' ') ? stem : stem.Replace('_', ' ');
        var parts = Separator().Split(text).Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        while (parts.Count > 1 && DiscCode().IsMatch(parts[0].ToUpperInvariant()))
        {
            parts.RemoveAt(0);
        }

        if (parts.Count > 0)
        {
            parts[0] = TrackNumber().Replace(parts[0], "");
        }

        // "01 - Artista - Título": sobra um número sozinho.
        if (parts.Count > 1 && parts[0].All(char.IsDigit) && parts[0].Length <= 3 && (parts.Count > 2 || parts[0].StartsWith('0')))
        {
            parts.RemoveAt(0);
        }

        // Só o que restou depois da limpeza conta: "Artista - Título - Karaokê" tem duas partes.
        var clean = parts.Where(p => !IsOnlyNoise(p)).Select(Clean).Where(p => p.Length > 0).ToList();
        return clean.Count > 0 ? clean : [Clean(stem)];
    }

    private static bool IsOnlyNoise(string part) => EdgeNoise().Replace(BracketNoise().Replace(" " + part + " ", ""), "").Trim(' ', '-').Length == 0;

    /// <summary>Nomes inteiros em maiúsculas ou minúsculas ganham a grafia comum; o resto fica como está.</summary>
    private static string FixCase(string text)
    {
        var letters = text.Where(char.IsLetter).ToArray();
        if (letters.Length < 4 || !(letters.All(char.IsUpper) || letters.All(char.IsLower)))
        {
            return text;
        }

        var words = text.ToLower(Portuguese).Split(' ');
        return string.Join(' ', words.Select((w, i) => i > 0 && SmallWords.Contains(w) ? w : Capitalize(w)));
    }

    private static string Capitalize(string word)
    {
        var index = word.AsSpan().IndexOfAnyInRange('a', 'z') is var ascii && ascii >= 0 ? ascii : 0;
        // "(ao" e "'fulano" começam depois do sinal; "é" já é a primeira letra.
        while (index > 0 && char.IsLetter(word[index - 1]))
        {
            index--;
        }

        return word.Length == 0 ? word : word[..index] + char.ToUpper(word[index], Portuguese) + word[(index + 1)..];
    }
}
