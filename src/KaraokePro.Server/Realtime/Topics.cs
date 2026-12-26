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

    /// <summary>Volumes, tom da música, efeitos das vozes e saída de som em uso.</summary>
    public const string Sound = "sound";

    /// <summary>O nível do que sai nas caixas, vinte vezes por segundo. Operadores.</summary>
    public const string OutputLevel = "output-level";

    /// <summary>Ajustes da televisão: tamanho da letra, borda e atraso da imagem; e se o teste de imagem e som está no ar.</summary>
    public const string Screen = "screen";

    /// <summary>Pastas da biblioteca e andamento da leitura. Administradores.</summary>
    public const string Import = "import";

    /// <summary>Dispositivos de áudio ligados ao PC. Administradores.</summary>
    public const string AudioDevices = "audio-devices";

    /// <summary>Microfones cadastrados, o estado de cada um e quem canta com qual.</summary>
    public const string Microphones = "microphones";

    /// <summary>Medidores dos microfones, vinte vezes por segundo. Assinar mantém os microfones abertos. Operadores.</summary>
    public const string Meters = "meters";

    /// <summary>A nota da música que está no palco, durante e depois dela.</summary>
    public const string Score = "score";

    /// <summary>A linha que cada voz desenha agora, vinte vezes por segundo, para a televisão.</summary>
    public const string Voice = "voice";

    /// <summary>As competições que as telas acompanham e uma versão que muda quando muda algum ranking.</summary>
    public const string Scoreboard = "scoreboard";

    /// <summary>Monitores e janela da televisão deste PC. Administradores.</summary>
    public const string Shell = "shell";
}
