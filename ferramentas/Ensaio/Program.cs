using KaraokePro.Audio.Devices;
using KaraokePro.Server;
using KaraokePro.Tools;
using Microsoft.Extensions.DependencyInjection;

// O servidor de verdade, com microfones simulados que cantam a melodia da música que está no palco.
// Serve aos testes das telas e a quem quer ver o programa andando num computador sem microfone.
// Aceita as opções do servidor. Na entrada padrão, um comando por linha:
//   cantar <voz> [centésimos fora do tom] [milissegundos de atraso]    as vozes vão de 1 a 3
//   calar <voz>
//   desligar <dispositivo>    ligar <dispositivo>                      usb, interface ou bluetooth
//   limpar                                                             recolhe a memória que ninguém usa mais
var stage = new RehearsalStage();
await using var server = await KaraokeServer.StartAsync(KaraokeServerOptions.Parse(args) with
{
    LogToConsole = true,
    ConfigureServices = services => services.AddSingleton<IAudioBackend>(stage.Backend),
});
stage.Follow(server.Services);
Console.WriteLine(server.DescribeAccess());

_ = Task.Run(async () =>
{
    while (await Console.In.ReadLineAsync() is { } line)
    {
        Console.WriteLine(stage.Obey(line) ? $"Feito: {line}" : $"Não entendi: {line}");
    }
});
await server.WaitForShutdownAsync();
