using KaraokePro.Core.Microphones;
using KaraokePro.Core.Settings;

namespace KaraokePro.Core.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly TempFolder _temp = new();

    [Fact]
    public void Tom_e_efeitos_ficam_nos_limites_e_salvar_o_mesmo_nao_avisa_ninguem()
    {
        var database = _temp.CreateDatabase();
        var store = new SettingsStore(database);
        var changes = 0;
        store.Changed += _ => changes++;

        store.Update<MixSettings>(_ => new MixSettings { Bass = 40, Treble = -40, Equalizer = [99, -99, 3], Echo = 200, EchoMs = 5, EchoRepeats = 99, Reverb = -1, ReverbSeconds = double.NaN });
        store.Update<MixSettings>(m => m with { Equalizer = [.. m.Equalizer] });

        Assert.Equal(1, changes);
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
        var store = new SettingsStore(_temp.CreateDatabase());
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

    public void Dispose() => _temp.Dispose();
}
