using KaraokePro.Server.Diagnostics;
using Microsoft.Extensions.Logging;

namespace KaraokePro.Server.Tests;

public sealed class FileLoggerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("karaoke-registro-").FullName;
    private readonly FileLoggerProvider _provider;
    private readonly ILogger _log;

    public FileLoggerTests()
    {
        _provider = new FileLoggerProvider(_folder);
        _log = _provider.CreateLogger("KaraokePro.Server.Teste");
    }

    [Fact]
    public void Ao_encerrar_tudo_esta_no_arquivo_e_ele_fica_solto()
    {
        for (var i = 0; i < 500; i++)
        {
            _log.LogInformation("linha {Number}", i);
        }

        _provider.Dispose();

        var file = Assert.Single(Directory.GetFiles(_folder));
        var lines = File.ReadAllLines(file);
        Assert.Equal(500, lines.Length);
        Assert.EndsWith("INFO  Teste: linha 499", lines[^1], StringComparison.Ordinal);
        File.Delete(file);

        // Quem ainda registra depois disso não recebe erro.
        _log.LogError("tarde demais");
    }

    [Fact]
    public void Arquivo_preso_por_outro_programa_nao_para_o_registro()
    {
        var path = Path.Combine(_folder, $"karaokepro-{DateTime.Now:yyyyMMdd}.log");
        using (new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            _log.LogWarning("enquanto estava preso");
            Thread.Sleep(100);
        }

        _log.LogWarning("depois de solto");
        _provider.Dispose();

        Assert.EndsWith("AVISO Teste: depois de solto", File.ReadAllLines(path)[^1], StringComparison.Ordinal);
    }

    public void Dispose()
    {
        _provider.Dispose();
        Directory.Delete(_folder, recursive: true);
    }
}
