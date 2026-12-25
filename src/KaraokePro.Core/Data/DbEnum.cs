namespace KaraokePro.Core.Data;

/// <summary>Enums são gravados como texto em minúsculas: o banco continua legível sem o programa.</summary>
public static class DbEnum
{
    public static string Text<T>(T value)
        where T : struct, Enum => value.ToString().ToLowerInvariant();

    public static T Parse<T>(string text)
        where T : struct, Enum => Enum.Parse<T>(text, ignoreCase: true);
}
