using Microsoft.Data.Sqlite;

namespace KaraokePro.Core.Data;

/// <summary>O que deu errado com o banco, dito para quem está na festa e não conhece bancos de dados.</summary>
public static class DatabaseTrouble
{
    // Códigos do SQLite: https://sqlite.org/rescode.html
    private const int Busy = 5;
    private const int Locked = 6;
    private const int ReadOnly = 8;
    private const int Io = 10;
    private const int Corrupt = 11;
    private const int Full = 13;
    private const int CantOpen = 14;
    private const int NotADatabase = 26;

    /// <summary>O conteúdo do arquivo está errado: tentar de novo não adianta.</summary>
    public static bool IsDamage(Exception error) => error is SqliteException { SqliteErrorCode: Corrupt or NotADatabase };

    /// <summary>Passa sozinho, ou depois que alguém libera espaço: vale guardar e tentar de novo.</summary>
    public static bool IsPassing(Exception error) => error is SqliteException { SqliteErrorCode: Busy or Locked or Full or Io or ReadOnly or CantOpen };

    /// <returns>Nulo quando o erro não é do banco.</returns>
    public static string? Explain(Exception error) => (error as SqliteException)?.SqliteErrorCode switch
    {
        null => null,
        Busy or Locked => "Outro programa está segurando os dados do karaokê. Tente de novo em alguns segundos.",
        Full => "O disco do computador está cheio. Apague alguma coisa nele para a festa continuar.",
        ReadOnly or CantOpen => "O Windows não está deixando gravar na pasta de dados do karaokê.",
        Io => "O disco do computador falhou, ou está cheio.",
        Corrupt or NotADatabase => "O arquivo de dados está danificado. Encerre e abra o Karaokê Pro: ele volta sozinho à última cópia boa.",
        _ => "O karaokê não conseguiu gravar os dados.",
    };

    internal static SqliteException Damage(string detail) => new($"O banco de dados está danificado: {detail}", Corrupt);
}
