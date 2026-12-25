namespace KaraokePro.Server;

public sealed record KaraokeServerOptions
{
    /// <summary>Banco, capas, registros e certificados. Fica fora da pasta do programa para sobreviver a atualizações.</summary>
    public required string DataDirectory { get; init; }

    /// <summary>Pasta das telas web. Por padrão, "wwwroot" ao lado do executável.</summary>
    public string? WebRoot { get; init; }

    /// <summary>Força uma porta em vez da configurada. Zero escolhe uma livre (testes).</summary>
    public int? HttpPort { get; init; }

    public int? HttpsPort { get; init; }

    public bool EnableHttps { get; init; } = true;

    public bool EnableDiscovery { get; init; } = true;

    public string HostLabel { get; init; } = "karaoke";

    /// <summary>Pasta criada na primeira vez para receber as músicas.</summary>
    public string MusicFolder { get; init; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic, Environment.SpecialFolderOption.DoNotVerify), "Karaokê Pro");

    /// <summary>Cantigas que acompanham o programa. Nulo: nenhuma.</summary>
    public string? DemoFolder { get; init; } = Path.Combine(AppContext.BaseDirectory, "demonstracao");

    /// <summary>Usa uma saída de som simulada: computadores sem placa de som e testes.</summary>
    public bool SilentSound { get; init; } = !OperatingSystem.IsWindows();

    /// <summary>Ajustes de serviços feitos por quem hospeda (janelas do Windows, testes).</summary>
    public Action<IServiceCollection>? ConfigureServices { get; init; }

    public bool LogToConsole { get; init; }

    public static string DefaultDataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "KaraokePro");

    /// <summary>
    /// Lê as opções da linha de comando:
    /// --dados &lt;pasta&gt;, --porta &lt;n&gt;, --porta-https &lt;n&gt;, --sem-https, --sem-descoberta, --sem-som,
    /// --musicas &lt;pasta&gt; e --web &lt;pasta&gt;.
    /// </summary>
    public static KaraokeServerOptions Parse(string[] args)
    {
        var defaults = new KaraokeServerOptions { DataDirectory = "" };
        return defaults with
        {
            DataDirectory = Text("--dados") ?? DefaultDataDirectory,
            WebRoot = Text("--web"),
            HttpPort = Number("--porta"),
            HttpsPort = Number("--porta-https"),
            EnableHttps = !args.Contains("--sem-https"),
            EnableDiscovery = !args.Contains("--sem-descoberta"),
            MusicFolder = Text("--musicas") ?? defaults.MusicFolder,
            SilentSound = defaults.SilentSound || args.Contains("--sem-som"),
        };

        string? Text(string name)
        {
            var index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }

        int? Number(string name) => int.TryParse(Text(name), out var value) ? value : null;
    }
}
