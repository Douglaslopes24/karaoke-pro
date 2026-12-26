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

    [Fact]
    public async Task Medidor_mostra_o_pico_e_quanto_a_protecao_segurou()
    {
        _backend.Add("caixa", isDefault: true);
        using var output = Open();
        using var player = new SongPlayer(_clock);
        output.Attach(player);
        Until(() => output.Status.Device is not null);
        await player.LoadAsync(new PlainSound([.. Enumerable.Range(0, 24_000 * 4).Select(i => (float)(0.25 * Math.Sin(i * 0.1)))]));
        player.Play();
        _backend.Advance(1000);
        output.TakeLevel();
        _backend.Advance(500);
        var quiet = output.TakeLevel();
        Assert.Equal((-12, 0), (Math.Round(quiet.PeakDb), Math.Round(quiet.HeldDb, 1)));

        // Quatro vezes mais alto estouraria: a proteção segura no teto e o medidor conta quanto.
        var loud = new Louder();
        output.Attach(loud);
        _backend.Advance(500);
        var held = output.TakeLevel();
        Assert.Equal(-0.3, held.PeakDb, 0.05);
        Assert.Equal(6.3, held.HeldDb, 0.3);

        output.Detach(loud);
        _backend.Advance(1500);
        output.TakeLevel();
        _backend.Advance(200);
        Assert.InRange(output.TakeLevel().HeldDb, 0, 0.1);
    }

    [Fact]
    public void Estalos_do_teste_soam_nos_segundos_inteiros_do_relogio()
    {
        _backend.Add("tv", isDefault: true);
        using var output = Open(new OutputChoice(BufferMs: 20, DelayMs: 150));
        output.Attach(new SyncClicks());
        Until(() => output.Status.Device is not null);
        _backend.Advance(4000);

        // O instante em que cada estalo é ouvido, contando o atraso da televisão.
        var (startMs, heard) = (_backend.Outputs[0].RecordingStartMs, _backend.Outputs[0].Recording);
        var clicks = new List<double>();
        for (var i = 0; i < heard.Length; i += 2)
        {
            var ms = startMs + (i / 96.0) + 150;
            if (Math.Abs(heard[i]) > 0.02 && (clicks.Count == 0 || ms - clicks[^1] > 500))
            {
                clicks.Add(ms);
            }
        }

        Assert.InRange(clicks.Count, 3, 5);
        Assert.All(clicks, ms => Assert.InRange(ms - (Math.Round(ms / 1000) * 1000), 0, 0.3));
    }

    [Fact]
    public void Hora_do_bloco_que_oscila_nao_repete_nem_corta_o_estalo()
    {
        var (clicks, random, heard) = (new SyncClicks(), new Random(4), new List<float>());
        for (var block = 0; block < 500; block++)
        {
            var stereo = new float[960];
            clicks.Mix(stereo, 7000 + (block * 10) + (random.NextDouble() * 0.6) - 0.3);
            heard.AddRange(Signal.Left(stereo));
        }

        // Quatro estalos inteiros, todos com a mesma energia.
        var energies = Enumerable.Range(1, 4).Select(n => Signal.Rms(heard.GetRange((n * 48_000) - 480, 4800).ToArray())).ToArray();
        Assert.All(energies, e => Assert.Equal(energies[0], e, energies[0] * 0.01));
        Assert.Equal(energies[0], Signal.Rms(heard.ToArray()) * Math.Sqrt(heard.Count / 4800.0 / 4), energies[0] * 0.01);
    }

    public void Dispose() => _backend.Dispose();

    private sealed class Louder : IMixerInput
    {
        public void Mix(Span<float> stereo, double playsAtMs)
        {
            foreach (ref var sample in stereo)
            {
                sample *= 8;
            }
        }
    }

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
