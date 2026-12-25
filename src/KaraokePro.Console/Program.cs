using KaraokePro.Server;
using KaraokePro.Server.Security;
using Microsoft.Extensions.DependencyInjection;

// As opções estão em KaraokeServerOptions.Parse.
await using var server = await KaraokeServer.StartAsync(KaraokeServerOptions.Parse(args) with { LogToConsole = true });
Console.WriteLine($"Controle:  {server.Addresses.PrimaryUrl}  ou  {server.Addresses.UrlFor(server.Addresses.LocalName)}");
Console.WriteLine($"PIN:       {server.Services.GetRequiredService<PairingService>().Pin}");
Console.WriteLine($"Painel:    {server.CreatePanelUrl()}");
Console.WriteLine($"Televisão: {server.CreateTvUrl()}");
Console.WriteLine("Ctrl+C encerra.");
await server.WaitForShutdownAsync();
