using KaraokePro.Audio.Capture;
using KaraokePro.Audio.Devices;
using KaraokePro.Tests;

namespace KaraokePro.Audio.Tests;

public sealed class LatencyTests : IDisposable
{
    private readonly Room _room = new();
    private readonly Random _random = new(6);

    [Theory]
    [InlineData(4)]
    [InlineData(37.5)]
    [InlineData(312)]
    [InlineData(890)]
    public async Task Atraso_medido_e_o_que_existe_entre_a_caixa_e_o_microfone(double delay)
    {
        // Um reflexo mais forte que o som direto, 5 ms depois, e o barulho da sala.
        var measured = await MeasureAsync(ms => (0.08 * Heard(ms - delay)) + (0.12 * Heard(ms - delay - 5)) + (0.004 * (_random.NextDouble() - 0.5)));

        Assert.Null(measured.Problem);
        Assert.Equal(delay, measured.DelayMs!.Value, 0.5);
        Assert.Equal((8, 8), (measured.Heard, measured.Played));
        Assert.InRange(measured.SpreadMs, 0, 0.5);
    }

    [Fact]
    public async Task Bluetooth_com_atraso_que_treme_ainda_e_medido()
    {
        // O atraso muda alguns milissegundos a cada segundo, e o microfone só ouve até 4 kHz.
        var measured = await MeasureAsync(ms => 0.2 * Heard(ms - 230 - (4 * Math.Sin(ms / 700))), sampleRate: 8_000, connection: AudioConnection.Bluetooth);

        Assert.Null(measured.Problem);
        Assert.Equal(230, measured.DelayMs!.Value, 5.0);
        Assert.InRange(measured.SpreadMs, 0.5, 8);
    }

    [Fact]
    public async Task Conversa_na_sala_nao_engana_a_medida()
    {
        var voice = SungVoice.Scale(_room.Clock.NowMs, 300, 40, 50, 57, 53, 60, 55, 62, 58, 64, 51, 57, 60, 55, 53, 50, 57);

        // Quem conversa perto do microfone chega mais forte que os bipes.
        var measured = await MeasureAsync(ms => (0.2 * Heard(ms - 60)) + (0.4 * voice.At(ms)));

        Assert.Null(measured.Problem);
        Assert.Equal(60, measured.DelayMs!.Value, 0.5);
    }

    [Fact]
    public async Task Sem_ouvir_o_teste_nao_ha_medida_e_o_motivo_e_dito()
    {
        var silent = await MeasureAsync(_ => 0);
        Assert.Null(silent.DelayMs);
        Assert.StartsWith("Nenhum som chegou pelo microfone", silent.Problem, StringComparison.Ordinal);

        var noisy = await MeasureAsync(_ => 0.2 * (_random.NextDouble() - 0.5));
        Assert.Null(noisy.DelayMs);
        Assert.StartsWith("O microfone não ouviu o teste com clareza", noisy.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Engasgo_no_meio_do_teste_faz_medir_de_novo()
    {
        // Uma vez só, o atraso muda; dali em diante ele é outro.
        var stall = _room.Clock.NowMs + 2300;
        var measured = await MeasureAsync(ms => 0.2 * Heard(ms - (ms < stall ? 36 : 44)));

        Assert.Null(measured.Problem);
        Assert.Equal(44, measured.DelayMs!.Value, 0.5);
        Assert.InRange(measured.SpreadMs, 0, 0.5);
    }

    [Fact]
    public async Task Atraso_que_pula_a_cada_bipe_nao_vira_numero()
    {
        var measured = await MeasureAsync(ms => 0.2 * Heard(ms - 100 - (40 * ((int)(ms / 400) % 3))));
        Assert.Null(measured.DelayMs);
        Assert.NotNull(measured.Problem);
    }

    public void Dispose() => _room.Dispose();

    private double Heard(double ms) => _room.Backend.Outputs[0].HeardAt(ms);

    private async Task<LatencyMeasurement> MeasureAsync(Func<double, double> signal, int sampleRate = 48_000, AudioConnection connection = AudioConnection.Usb)
    {
        if (_room.Backend.Devices(AudioDirection.Input).Count == 0)
        {
            _room.Backend.AddMicrophone("mic", new VirtualSound((ms, _) => signal(ms)), sampleRate: sampleRate, connection: connection);
            _room.Use(new MicrophoneSetup("m1", "mic", "mic"));
            _room.UntilListening("m1");
        }

        _room.Backend.Feed("mic", new VirtualSound((ms, _) => signal(ms)));
        return await LatencyProbe.MeasureAsync(_room.Output, _room.Bank["m1"]!, (ms, _) =>
        {
            _room.Advance(ms);
            return Task.CompletedTask;
        });
    }
}
