namespace KaraokePro.Server.Api;

/// <summary>
/// Uma opção de uma lista fechada no endereço, escrita como no resto da API: <c>?by=average</c>. O que não
/// está na lista é recusado com 400.
/// </summary>
internal readonly record struct Choice<T>(T Value)
    where T : struct, Enum
{
    public static bool TryParse(string? text, out Choice<T> choice)
    {
        var isKnown = Enum.TryParse<T>(text, ignoreCase: true, out var value) && Enum.IsDefined(value);
        choice = new Choice<T>(value);
        return isKnown;
    }
}
