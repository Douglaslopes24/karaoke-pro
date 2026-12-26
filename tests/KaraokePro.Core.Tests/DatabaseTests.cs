using KaraokePro.Core.Data;
using KaraokePro.Core.Settings;

namespace KaraokePro.Core.Tests;

public sealed class DatabaseTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Migrar_duas_vezes_nao_altera_nada()
    {
        using var database = new Database(_temp.File("a.db"));
        var first = database.Migrate();
        var second = database.Migrate();

        Assert.Equal(first, second);
        Assert.Equal(Database.LoadMigrations()[^1].Version, first);
    }

    [Fact]
    public void Migracoes_tem_numeros_em_sequencia()
    {
        var versions = Database.LoadMigrations().Select(m => m.Version).ToList();
        Assert.Equal(Enumerable.Range(1, versions.Count), versions);
    }

    [Fact]
    public void Atualizar_um_banco_com_dados_guarda_uma_copia_antes()
    {
        var database = _temp.CreateDatabase();
        database.Write(c => c.Execute("INSERT INTO settings (section, value, updated_at) VALUES ('x', '1', 0)"));
        // Simula um banco de versão anterior, em que a última migração ainda não rodou.
        var last = Database.LoadMigrations()[^1].Version;
        if (last == 1)
        {
            return;
        }

        database.Write(c => c.Execute("DELETE FROM schema_migrations WHERE version = $v", ("$v", last)));
        Assert.ThrowsAny<Exception>(() => database.Migrate());

        var copy = Assert.Single(Directory.GetFiles(_temp.File("copias")));
        using var restored = new Database(copy);
        Assert.Equal("1", restored.Read(c => c.Scalar<string>("SELECT value FROM settings WHERE section = 'x'")));
    }

    [Fact]
    public void Dados_de_uma_versao_mais_nova_nao_sao_abertos_nem_alterados()
    {
        var database = _temp.CreateDatabase();
        var next = Database.LoadMigrations()[^1].Version + 1;
        database.Write(c => c.Execute("INSERT INTO schema_migrations (version, name, applied_at) VALUES ($v, 'futura', 0)", ("$v", next)));

        var error = Assert.Throws<InvalidOperationException>(() => database.Migrate());

        Assert.Contains("versão mais nova", error.Message, StringComparison.Ordinal);
        Assert.Equal(next, database.Read(c => c.Scalar<int>("SELECT MAX(version) FROM schema_migrations")));
        Assert.False(Directory.Exists(_temp.File("copias")));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(5000, true)]
    public void Banco_estragado_volta_a_ultima_copia_boa(int damageAt, bool hasCrashed)
    {
        var file = _temp.File("festa.db");
        using (var database = new Database(file))
        {
            database.Migrate();
            Put(database, "ontem");
            database.Backup(Database.AutomaticCopy);
            Put(database, "hoje");
            Assert.Null(database.Restoration);
        }

        // Uma cópia mais nova, mas que também não presta.
        var copies = _temp.File("copias");
        Damage(File.OpenWrite(Path.Combine(copies, "festa-29990101-000000-000-manual.db")), 0);
        Damage(File.OpenWrite(file), damageAt);
        if (hasCrashed)
        {
            // O começo do arquivo está bom: só quem confere tudo percebe, e isso é feito depois de uma queda.
            File.WriteAllText(file + ".aberto", "");
        }

        using var restored = new Database(file);
        restored.Migrate();

        Assert.True(Has(restored, "ontem"));
        Assert.False(Has(restored, "hoje"));
        Assert.NotNull(restored.Restoration?.CopiedAt);
        Assert.True(File.Exists(restored.Restoration.DamagedFile));
        Assert.False(restored.IsDamaged);
    }

    [Fact]
    public void Sem_nenhuma_copia_boa_recomeca_vazio_e_guarda_o_arquivo_estragado()
    {
        var file = _temp.File("festa.db");
        File.WriteAllText(file, "isto não é um banco");
        using var database = new Database(file);
        database.Migrate();

        Assert.Null(database.Restoration!.CopiedAt);
        Assert.Equal("isto não é um banco", File.ReadAllText(database.Restoration.DamagedFile));
        Put(database, "vida nova");
        Assert.True(Has(database, "vida nova"));
    }

    [Fact]
    public void Cada_tipo_de_copia_tem_o_seu_limite()
    {
        var database = _temp.CreateDatabase();
        database.Backup(Database.AutomaticCopy);
        for (var i = 0; i < 7; i++)
        {
            database.Backup(Database.ManualCopy);
        }

        var copies = Directory.GetFiles(_temp.File("copias")).Select(Path.GetFileName).ToList();
        Assert.Equal(4, copies.Count(c => c!.Contains("manual", StringComparison.Ordinal)));
        Assert.Single(copies, c => c!.Contains("automatica", StringComparison.Ordinal));
        Assert.Equal(5, copies.Count);
        Assert.InRange(DateTimeOffset.UtcNow - database.LastCopyAt(Database.AutomaticCopy)!.Value, TimeSpan.Zero, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public void Erro_no_meio_da_gravacao_desfaz_tudo()
    {
        var database = _temp.CreateDatabase();
        Assert.Throws<InvalidOperationException>(() => database.Write(c =>
        {
            c.Execute("INSERT INTO settings (section, value, updated_at) VALUES ('meio', '1', 0)");
            throw new InvalidOperationException();
        }));

        Assert.Equal(0, database.Read(c => c.Scalar<int>("SELECT COUNT(*) FROM settings WHERE section = 'meio'")));
    }

    [Fact]
    public async Task Gravacoes_simultaneas_nao_dao_banco_ocupado()
    {
        var database = _temp.CreateDatabase();
        await Parallel.ForEachAsync(Enumerable.Range(0, 200), async (i, _) =>
        {
            await Task.Yield();
            database.Write(c => c.Execute("INSERT INTO settings (section, value, updated_at) VALUES ($s, '1', 0)", ("$s", $"n{i}")));
        });

        Assert.Equal(200, database.Read(c => c.Scalar<int>("SELECT COUNT(*) FROM settings WHERE section LIKE 'n%'")));
    }

    [Fact]
    public void Configuracao_volta_ao_padrao_se_o_valor_estiver_corrompido()
    {
        var database = _temp.CreateDatabase();
        database.Write(c => c.Execute("INSERT INTO settings (section, value, updated_at) VALUES ('server', '{quebrado', 0)"));

        Assert.Equal("Karaokê Pro", new SettingsStore(database).Get<ServerSettings>().Name);
    }

    [Fact]
    public void Configuracao_persiste_avisa_e_e_trazida_aos_limites()
    {
        var database = _temp.CreateDatabase();
        var store = new SettingsStore(database);
        var changes = new List<string>();
        store.Changed += changes.Add;

        store.Update<ServerSettings>(s => s with { Name = "  Karaokê da Sala  ", HttpPort = 99999 });
        store.Update<ServerSettings>(s => s with { Name = "Karaokê da Sala" });

        var reloaded = new SettingsStore(database).Get<ServerSettings>();
        Assert.Equal("Karaokê da Sala", reloaded.Name);
        Assert.Equal(80, reloaded.HttpPort);
        Assert.Equal(["server"], changes);
    }

    private static void Put(Database database, string section)
        => database.Write(c => c.Execute("INSERT INTO settings (section, value, updated_at) VALUES ($s, '1', 0)", ("$s", section)));

    private static bool Has(Database database, string section)
        => database.Read(c => c.Scalar<int>("SELECT COUNT(*) FROM settings WHERE section = $s", ("$s", section))) == 1;

    private static void Damage(FileStream file, int at)
    {
        using (file)
        {
            file.Position = at;
            file.Write(Enumerable.Repeat((byte)0xA5, 6000).ToArray());
        }
    }
}
