using KaraokePro.Server;

namespace KaraokePro.Desktop;

internal static class Program
{
    /// <summary>
    /// Além das opções do servidor: --bandeja abre sem a janela do painel (início com o Windows),
    /// --tv abre a televisão mesmo com um monitor só e --encerrar fecha quem já está aberto
    /// (usado pelo instalador antes de atualizar).
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        var options = KaraokeServerOptions.Parse(args);
        using var instance = new SingleInstance(options.DataDirectory);

        if (args.Contains("--encerrar"))
        {
            return instance.IsFirst || instance.AskToQuit(TimeSpan.FromSeconds(20)) ? 0 : 1;
        }

        if (!instance.IsFirst)
        {
            // Já está rodando: só traz o painel para a frente.
            instance.AskToShow();
            return 0;
        }

        using var app = new DesktopApp(options, instance, openPanel: !args.Contains("--bandeja"), openTv: args.Contains("--tv"));
        Application.Run(app);
        return app.ExitCode;
    }
}
