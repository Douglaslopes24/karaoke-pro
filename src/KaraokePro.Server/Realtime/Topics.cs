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

    /// <summary>Música no palco e quem está esperando.</summary>
    public const string Queue = "queue";

    public const string Participants = "participants";

    public const string Playlists = "playlists";

    /// <summary>Quantidade de músicas e uma versão que muda quando o catálogo muda.</summary>
    public const string Library = "library";

    /// <summary>Quem está no palco, o ponto da música e a contagem para a próxima.</summary>
    public const string Stage = "stage";

    /// <summary>Volumes e saída de som em uso.</summary>
    public const string Sound = "sound";

    /// <summary>Ajustes da televisão: tamanho da letra, borda e atraso da imagem.</summary>
    public const string Screen = "screen";

    /// <summary>Pastas da biblioteca e andamento da leitura. Administradores.</summary>
    public const string Import = "import";

    /// <summary>Dispositivos de áudio ligados ao PC. Administradores.</summary>
    public const string AudioDevices = "audio-devices";

    /// <summary>Monitores e janela da televisão deste PC. Administradores.</summary>
    public const string Shell = "shell";
}
