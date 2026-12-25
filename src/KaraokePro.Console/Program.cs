using KaraokePro.Server;

// As opções estão em KaraokeServerOptions.Parse.
await using var server = await KaraokeServer.StartAsync(KaraokeServerOptions.Parse(args) with { LogToConsole = true });
Console.WriteLine(server.DescribeAccess());
await server.WaitForShutdownAsync();
