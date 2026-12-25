using System.Diagnostics;
using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Dsp;
using KaraokePro.Audio.Playback;
using KaraokePro.Core.Time;
using Microsoft.Extensions.Logging.Abstractions;

namespace KaraokePro.Audio.Tests;

public sealed class OutputTests : IDisposable
{
    private readonly ManualClock _clock = new();
    private readonly VirtualBackend _backend;

    public OutputTests() => _backend = new VirtualBackend(_clock) { Record = true };

    [Fact]
    public void Segue_a_saida_padrao_quando_nenhuma_foi_escolhida()
    {
        _backend.Add("notebook", isDefault: true);
        _backend.Add("tv", connection: AudioConnection.Hdmi);
        using var output = Open();
        Until(() => output.Status.Device?.Id == "notebook");

        _backend.SetDefault("tv");
        Until(() => output.Status.Device?.Id == "tv");
        Assert.Null(output.Status.Problem);
    }

    [Fact]
    public void Saida_escolhida_que_some_passa_para_outra_e_volta_quando_reaparece()
    {
        _backend.Add("notebook", isDefault: true);
        _backend.Add("tv", name: "TV da Sala");
        using var output = Open(new OutputChoice("tv", "TV da Sala"));
        Until(() => output.Status.Device?.Id == "tv");
        Assert.Null(output.Status.Problem);

        _backend.Remove("tv");
        Until(() => output.Status.Device?.Id == "notebook");
        Assert.Contains("TV da Sala", output.Status.Problem, StringComparison.Ordinal);

        _backend.Add("tv", name: "TV da Sala");
        Until(() => output.Status.Device?.Id == "tv" && output.Status.Problem is null);
    }

    [Fact]
    public async Task Sem_nenhuma_saida_a_musica_espera_e_continua_do_mesmo_ponto()
    {
        _backend.Add("caixa", isDefault: true);
        using var output = Open();
        using var player = new SongPlayer(_clock);
        output.Attach(player);
        Until(() => output.Status.Device is not null);
        await player.LoadAsync(new CountingSound(20));
        player.Play();
        _backend.Advance(1000);

        _backend.Remove("caixa");
        Until(() => output.Status.Device is null);
        Assert.Contains("Nenhuma saída", output.Status.Problem, StringComparison.Ordinal);
        _backend.Advance(5000);
        var waiting = player.PositionAt(_clock.NowMs);
        Assert.False(waiting.IsMoving);
        Assert.InRange(waiting.Ms, 990, 1001);

        _backend.Add("outra", isDefault: true);
        Until(() => output.Status.Device?.Id == "outra");
        _backend.Advance(500);
        Assert.InRange(player.PositionAt(_clock.NowMs).Ms, 1440, 1480);
    }

    [Fact]
    public void Saida_ocupada_mostra_o_motivo_e_tenta_de_novo()
    {
        _backend.Add("caixa", isDefault: true);
        _backend.RefuseToOpen = "O dispositivo está sendo usado por outro programa em modo exclusivo.";
        using var output = Open();
        Until(() => output.Status.Problem is not null);
        Assert.Contains("outro programa", output.Status.Problem, StringComparison.Ordinal);

        _backend.RefuseToOpen = null;
        _backend.Add("microfone", AudioDirection.Input);
        Until(() => output.Status.Device?.Id == "caixa");
    }

    [Fact]
    public void Atraso_da_televisao_desloca_a_linha_do_tempo()
    {
        _backend.Add("tv", isDefault: true);
        using var output = Open(new OutputChoice(BufferMs: 20, DelayMs: 150));
        var heard = new HeardAt();
        output.Attach(heard);
        Until(() => output.Status.Device is not null);
        _backend.Advance(10);
        Assert.Equal(170 + Limiter.DelayMs, heard.FirstMs, 0.001);
    }

    public void Dispose() => _backend.Dispose();

    private AudioOutput Open(OutputChoice? choice = null) => new(_backend, choice ?? new OutputChoice(), NullLogger<AudioOutput>.Instance);

    private static void Until(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.ElapsedMilliseconds < 5000, "Não aconteceu a tempo.");
            Thread.Sleep(5);
        }
    }

    private sealed class HeardAt : IMixerInput
    {
        public double FirstMs { get; private set; } = double.NaN;

        public void Mix(Span<float> stereo, double playsAtMs) => FirstMs = double.IsNaN(FirstMs) ? playsAtMs : FirstMs;
    }
}
