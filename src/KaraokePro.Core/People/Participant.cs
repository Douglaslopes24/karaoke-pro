namespace KaraokePro.Core.People;

/// <param name="Color">Índice da tinta do avatar, de 0 a 7.</param>
/// <param name="Avatar">Arquivo em avatares/, quando a pessoa enviou uma foto.</param>
/// <param name="CreatedBy">Aparelho que cadastrou.</param>
public sealed record Participant(long Id, string Name, int Color, string? Avatar, string CreatedBy)
{
    public const int Colors = 8;
    public const int MaxName = 32;
}
