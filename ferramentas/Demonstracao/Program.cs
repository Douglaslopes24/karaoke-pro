using KaraokePro.Tools;

// Escreve as músicas de demonstração: dotnet run --project ferramentas/Demonstracao -- <pasta>
var folder = args.Length > 0 ? args[0] : Path.Combine("src", "KaraokePro.Server", "demonstracao");
Directory.CreateDirectory(folder);
foreach (var song in DemoSongs.All())
{
    File.WriteAllBytes(Path.Combine(folder, song.FileName), song.Data);
    Console.WriteLine($"{song.FileName}: {song.Data.Length:N0} bytes");
}
