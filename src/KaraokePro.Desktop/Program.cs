using KaraokePro.Server;

namespace KaraokePro.Desktop;

internal static class Program
{
    /// <summary>
    /// Além das opções do servidor: --bandeja abre sem a janela do painel (início com o Windows) e
    /// --tv abre a televisão mesmo com um monitor só. O instalador usa outras duas, que só dão o recado
    /// e saem: --iniciar-com-windows e --encerrar, que fecha quem está aberto e responde 0 se fechou,
    /// 1 se não conseguiu e 2 se não havia nenhum.
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("--iniciar-com-windows"))
        {
            WindowsIntegration.StartsWithWindows = true;
            return 0;
        }

        ApplicationConfiguration.Initialize();
        var options = KaraokeServerOptions.Parse(args);
        using var instance = new SingleInstance(options.DataDirectory);

        if (args.Contains("--encerrar"))
        {
            return instance.IsFirst ? 2 : instance.AskToQuit(TimeSpan.FromSeconds(20)) ? 0 : 1;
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
