using KaraokePro.Core.Data;
using KaraokePro.Core.Microphones;
using KaraokePro.Core.Settings;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace KaraokePro.Core.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly TempFolder _temp = new();

    [Fact]
    public void Tom_e_efeitos_ficam_nos_limites_e_salvar_o_mesmo_nao_avisa_ninguem()
    {
        var database = _temp.CreateDatabase();
        using var store = new SettingsStore(database);
        var changes = 0;
        store.Changed += _ => changes++;

        store.Update<MixSettings>(_ => new MixSettings { Bass = 40, Treble = -40, Equalizer = [99, -99, 3], Echo = 200, EchoMs = 5, EchoRepeats = 99, Reverb = -1, ReverbSeconds = double.NaN });
        store.Update<MixSettings>(m => m with { Equalizer = [.. m.Equalizer] });

        Assert.Equal(1, changes);
        store.SaveRest();
        var read = new SettingsStore(database).Get<MixSettings>();
        Assert.Equal([12, -12, 3, 0, 0, 0, 0], read.Equalizer);
        Assert.Equal((12, -12, 100, 80, 80), (read.Bass, read.Treble, read.Echo, read.EchoMs, read.EchoRepeats));
        Assert.Equal((0, 1.8, true), (read.Reverb, read.ReverbSeconds, read.CutsHowl));

        store.Update<MixSettings>(m => m with { Equalizer = [12, -12, 3, 0, 0, 0, 1] });
        Assert.Equal(2, changes);
        Assert.Equal(7, (new MixSettings { Equalizer = null! }).Normalize().Equalizer.Count);
    }

    [Fact]
    public void O_som_de_cada_voz_e_guardado_com_o_microfone()
    {
        using var store = new SettingsStore(_temp.CreateDatabase());
        var profile = new MicrophoneProfile { Id = "m1", Name = "Azul", DeviceId = "usb", DeviceName = "USB" };
        Assert.Equal((NoiseReduction.Light, 100), (profile.Noise, profile.Effects));
        MicrophoneProfile Save(MicrophoneProfile wanted) => store.Update<MicrophoneSettings>(_ => new MicrophoneSettings { Microphones = [wanted] }).Microphones[0];

        var saved = Save(profile with { Bass = 30, Mid = -3, Treble = -30, Noise = (NoiseReduction)9, Effects = 150 });
        Assert.Equal((12, -3, -12, NoiseReduction.Light, 100), (saved.Bass, saved.Mid, saved.Treble, saved.Noise, saved.Effects));

        // Mudar só um destes já é uma mudança.
        var changes = 0;
        store.Changed += _ => changes++;
        foreach (var change in new[] { saved with { Bass = 1 }, saved with { Mid = 1 }, saved with { Treble = 1 }, saved with { Noise = NoiseReduction.Strong }, saved with { Effects = 1 } })
        {
            Save(change);
        }

        Assert.Equal(5, changes);
    }

    [Fact]
    public async Task Volume_muda_na_hora_com_outro_programa_segurando_o_banco()
    {
        var database = _temp.CreateDatabase();
        using var store = new SettingsStore(database);
        var changes = new List<(string Section, int Volume)>();
        store.Changed += section => changes.Add((section, store.Get<SoundSettings>().MusicVolume));
        using var other = new SqliteConnection($"Data Source={database.FilePath};Pooling=False");
        other.Open();
        other.Execute("BEGIN IMMEDIATE;");

        // Uma configuração comum só vale depois de gravada, e espera.
        var waiting = Task.Run(() => store.Update<StageSettings>(s => s with { AnnounceSeconds = 17 }));
        await Task.Delay(100);
        for (var volume = 60; volume >= 10; volume--)
        {
            store.Update<SoundSettings>(s => s with { MusicVolume = volume });
        }

        Assert.Equal(51, changes.Count);
        Assert.Equal((SoundSettings.SectionName, 10), changes[^1]);
        Assert.False(waiting.IsCompleted);

        other.Execute("COMMIT;");
        await waiting;
        store.SaveRest();
        var read = new SettingsStore(database);
        Assert.Equal((10, 17), (read.Get<SoundSettings>().MusicVolume, read.Get<StageSettings>().AnnounceSeconds));
    }

    [Fact]
    public void Sem_conseguir_gravar_o_volume_continua_valendo_e_vai_para_o_disco_ao_fechar()
    {
        var database = _temp.CreateDatabase();
        var notes = new Notes();
        using (var store = new SettingsStore(database, notes))
        {
            database.Write(c => c.Execute("CREATE TRIGGER cheio BEFORE INSERT ON settings BEGIN SELECT RAISE(ABORT, 'sem espaço'); END;"));
            Assert.Throws<SqliteException>(() => store.Update<StageSettings>(s => s with { AnnounceSeconds = 17 }));
            store.Update<SoundSettings>(s => s with { MusicVolume = 15 });
            store.SaveRest();
            store.Update<MixSettings>(m => m with { Echo = 5 });
            store.SaveRest();

            Assert.Equal((15, 5, new StageSettings().AnnounceSeconds), (store.Get<SoundSettings>().MusicVolume, store.Get<MixSettings>().Echo, store.Get<StageSettings>().AnnounceSeconds));
            Assert.Equal(new SoundSettings().MusicVolume, new SettingsStore(database).Get<SoundSettings>().MusicVolume);
            Assert.Contains("ainda não foram gravados", Assert.Single(notes.Lines), StringComparison.Ordinal);
            database.Write(c => c.Execute("DROP TRIGGER cheio;"));
        }

        var read = new SettingsStore(database);
        Assert.Equal((15, 5), (read.Get<SoundSettings>().MusicVolume, read.Get<MixSettings>().Echo));
    }

    [Fact]
    public async Task Volume_arrastado_e_gravado_sozinho_e_uma_vez_so()
    {
        var database = _temp.CreateDatabase();
        database.Write(c => c.Execute("CREATE TABLE gravadas (valor TEXT); CREATE TRIGGER conta AFTER INSERT ON settings BEGIN INSERT INTO gravadas VALUES (new.value); END;"));
        using var store = new SettingsStore(database);
        for (var volume = 1; volume <= 40; volume++)
        {
            store.Update<SoundSettings>(s => s with { MusicVolume = volume });
        }

        IReadOnlyList<string> saved = [];
        for (var i = 0; i < 100 && saved.Count == 0; i++)
        {
            await Task.Delay(50);
            saved = database.Read(c => c.Query("SELECT valor FROM gravadas", r => r.GetString(0)));
        }

        Assert.Contains("\"musicVolume\":40", Assert.Single(saved), StringComparison.Ordinal);
    }

    public void Dispose() => _temp.Dispose();

    private sealed class Notes : ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Lines.Add(formatter(state, exception));
    }
}
