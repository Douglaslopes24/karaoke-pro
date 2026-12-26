namespace KaraokePro.Core.Devices;

/// <summary>O que cada aparelho pode fazer. A ordem importa: papéis maiores incluem os menores.</summary>
public enum DeviceRole
{
    /// <summary>Tela da televisão: só lê o estado e a mídia.</summary>
    Display = 0,

    /// <summary>Convidado: pesquisa, favorita e põe músicas na fila; mexe só no que ele mesmo pôs.</summary>
    Guest = 1,

    /// <summary>Operador: controla a reprodução, o volume, a fila inteira e os participantes.</summary>
    Operator = 2,

    /// <summary>Administrador: configura o servidor, a biblioteca, o áudio e os aparelhos.</summary>
    Admin = 3,
}

public enum DeviceKind
{
    Tablet,
    Phone,
    Computer,
    Tv,
}

public sealed record Device
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public required DeviceKind Kind { get; init; }

    public required string Platform { get; init; }

    public required DeviceRole Role { get; init; }

    public required string PairedBy { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset LastSeenAt { get; init; }

    public string? LastAddress { get; init; }

    /// <summary>Aparelhos internos são o próprio painel e a própria TV do PC; não aparecem para remover.</summary>
    public bool IsInternal => PairedBy == "local";
}

/// <summary>Quando um aparelho fez o último pedido, e de onde.</summary>
public sealed record DeviceVisit(DateTimeOffset At, string? Address);
