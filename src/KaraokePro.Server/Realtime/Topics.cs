namespace KaraokePro.Server.Realtime;

/// <summary>Nomes dos tópicos do WebSocket. Os mesmos nomes existem em src/web/shared/protocol.ts.</summary>
public static class Topics
{
    /// <summary>Nome do servidor e endereços. Todos os aparelhos.</summary>
    public const string Server = "server";

    /// <summary>QR Code e PIN. Televisão, operadores e administradores.</summary>
    public const string Pairing = "pairing";

    /// <summary>Aparelhos pareados e quem está conectado. Administradores.</summary>
    public const string Devices = "devices";

    /// <summary>Monitores e janela da televisão deste PC. Administradores.</summary>
    public const string Shell = "shell";
}
