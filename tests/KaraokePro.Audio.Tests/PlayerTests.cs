using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Playback;
using KaraokePro.Core.Time;
using Microsoft.Extensions.Logging.Abstractions;

namespace KaraokePro.Audio.Tests;

public sealed class PlayerTests : IDisposable
{
    private readonly ManualClock _clock = new(1000);
    private readonly VirtualBackend _backend;
    private readonly SongPlayer _player;
    private readonly IAudioStream _stream;

    public PlayerTests()
    {
        _backend = new VirtualBackend(_clock) { Record = true };
        _backend.Add("caixa", isDefault: true);
        _player = new SongPlayer(_clock);
        _stream = _backend.OpenOutput(new OutputRequest("caixa", BufferMs: 30), (block, at) => _player.Mix(block, at), _ => { });
    }

    [Theory]
    [InlineData(1.25)]
    [InlineData(10)]
    public void Placa_de_blocos_curtos_tambem_lembra_dez_segundos(double blockMs)
    {
        // Oito segundos tocando, um de pausa e um tocando de novo, de outro ponto.
        var track = new PositionTrack();
        track.Restart(500);
        for (double at = 0; at < 10_000; at += blockMs)
        {
            var (position, duration) = at < 8000 ? (500 + at, blockMs) : at < 9000 ? (8500, 0) : (20_000 + at - 9000, blockMs);
            track.Add(at, position, duration);
        }

        foreach (var at in new[] { 3, 1234.5, 7996 })
        {
            Assert.True(track.At(at) is { IsMoving: true } played && Math.Abs(played.Ms - 500 - at) < 0.01, $"{at} ms");
        }

        Assert.Equal(new SongPosition(8500, false), track.At(8700));
        Assert.Equal(new SongPosition(20_500, true), track.At(9500));
    }

    [Fact]
    public async Task O_que_soa_e_a_posicao_informada_sao_o_mesmo_ponto()
    {
        await _player.LoadAsync(new CountingSound(10));
        _backend.Advance(100);
        Assert.Equal(new SongPosition(0, false), _player.PositionAt(_clock.NowMs));

        _player.Play();
        _backend.Advance(2500);

        // A placa segura 30 ms: o ouvinte está sempre esse tanto atrás do que já foi entregue.
        var position = _player.PositionAt(_clock.NowMs);
        Assert.True(position.IsMoving);
        Assert.Equal(CountingSound.ValueAt(position.Ms), Heard(_clock.NowMs), 0.002);
        Assert.InRange(position.Ms, 2460, 2480);

        // E no passado recente também, que é o que a pontuação consulta.
        Assert.Equal(position.Ms - 400, _player.PositionAt(_clock.NowMs - 400).Ms, 0.01);
        Assert.Equal(CountingSound.ValueAt(position.Ms - 400), Heard(_clock.NowMs - 400), 0.002);
    }

    [Fact]
    public async Task Pausar_para_no_lugar_e_retomar_continua_dali()
    {
        await _player.LoadAsync(new CountingSound(10));
        _player.Play();
        _backend.Advance(1000);
        _player.Pause();
        _backend.Advance(500);

        var paused = _player.PositionAt(_clock.NowMs);
        Assert.False(paused.IsMoving);
        Assert.InRange(paused.Ms, 1000, 1025);
        Assert.Equal(0, Heard(_clock.NowMs));

        _backend.Advance(3000);
        Assert.Equal(paused, _player.PositionAt(_clock.NowMs));

        _player.Play();
        _backend.Advance(500);
        var resumed = _player.PositionAt(_clock.NowMs);
        Assert.InRange(resumed.Ms, paused.Ms + 460, paused.Ms + 480);
        Assert.Equal(CountingSound.ValueAt(resumed.Ms), Heard(_clock.NowMs), 0.002);
    }

    [Fact]
    public async Task Ir_para_outro_ponto_nao_da_estalo_nem_perde_a_conta()
    {
        await _player.LoadAsync(new CountingSound(60));
        _player.Play();
        _backend.Advance(700);
        await _player.SeekAsync(42_300);
        _backend.Advance(1000);

        var position = _player.PositionAt(_clock.NowMs);
        Assert.InRange(position.Ms, 43_230, 43_280);
        Assert.Equal(CountingSound.ValueAt(position.Ms), Heard(_clock.NowMs), 0.002);
        // Nenhum salto maior que o da própria rampa de volume.
        Assert.InRange(LargestStep(Around(_clock.NowMs - 1000, 120)), 0, 0.02f);
    }

    [Fact]
    public async Task O_fim_so_chega_quando_a_ultima_amostra_soa()
    {
        await _player.LoadAsync(new CountingSound(2));
        _player.Play();
        _backend.Advance(2020);
        Assert.False(_player.HasEnded);
        _backend.Advance(20);
        Assert.True(_player.HasEnded);
        Assert.Equal(2000, _player.PositionAt(_clock.NowMs).Ms, 0.01);

        // Voltar depois do fim funciona.
        await _player.SeekAsync(500);
        _backend.Advance(200);
        Assert.False(_player.HasEnded);
        Assert.True(_player.PositionAt(_clock.NowMs).IsMoving);
    }

    [Fact]
    public async Task Disco_lento_segura_a_posicao_junto_com_o_som()
    {
        using var gate = new ManualResetEventSlim(true);
        var sound = new CountingSound(30) { Gate = gate };
        await _player.LoadAsync(sound);
        // Deixa a fila encher e então o disco para.
        await Task.Delay(200);
        gate.Reset();
        _player.Play();
        _backend.Advance(8000);

        var stuck = _player.PositionAt(_clock.NowMs);
        Assert.False(stuck.IsMoving);
        Assert.InRange(stuck.Ms, 5000, 5600);
        Assert.True(_player.Underruns > 0);

        gate.Set();
        await Task.Delay(200);
        _backend.Advance(500);
        var resumed = _player.PositionAt(_clock.NowMs);
        Assert.InRange(resumed.Ms, stuck.Ms + 440, stuck.Ms + 480);
        Assert.Equal(CountingSound.ValueAt(resumed.Ms), Heard(_clock.NowMs), 0.002);
    }

    [Fact]
    public async Task Volume_muda_em_rampa()
    {
        await _player.LoadAsync(new CountingSound(10));
        _player.Play();
        _backend.Advance(500);
        _player.Gain = 0.5f;
        _backend.Advance(300);
        Assert.Equal(CountingSound.ValueAt(_player.PositionAt(_clock.NowMs).Ms) / 2, Heard(_clock.NowMs), 0.002);
        Assert.InRange(LargestStep(Around(_clock.NowMs - 270, 100)), 0, 0.01f);
    }

    [Fact]
    public async Task Arquivo_que_falha_avisa_sem_derrubar_o_audio()
    {
        await Assert.ThrowsAsync<SongSoundException>(() => _player.LoadAsync(new CountingSound(10) { FailAfter = 0 }));

        // Falha no meio: o que já estava pronto toca, e enquanto ela insiste a música não acabou.
        var sound = new CountingSound(10) { FailAfter = 48_000 };
        await _player.LoadAsync(sound);
        _player.Play();
        _backend.Advance(2000);
        Assert.False(_player.HasEnded);

        await UntilAsync(() => _player.Error is not null);
        _backend.Advance(100);
        Assert.True(_player.HasEnded);
        Assert.IsType<SongSoundException>(_player.Error);
        Assert.Equal(6, sound.Opened);
    }

    [Fact]
    public async Task Disco_que_volta_em_menos_de_um_segundo_nao_se_ouve_na_musica()
    {
        var sound = new CountingSound(10) { FailAfter = 110_400, Failures = 2 };
        await _player.LoadAsync(sound);
        _player.Play();
        _backend.Advance(1500);
        await UntilAsync(() => sound.Opened == 3);
        await Task.Delay(50);
        _backend.Advance(1500);

        // O trecho aberto de novo emenda no anterior: nem buraco, nem repetição.
        Assert.Equal(0, _player.Underruns);
        Assert.Null(_player.Error);
        for (var ago = 1000.0; ago >= 0; ago -= 7)
        {
            Assert.Equal(CountingSound.ValueAt(_player.PositionAt(_clock.NowMs - ago).Ms), Heard(_clock.NowMs - ago), 0.002);
        }

        Assert.InRange(_player.PositionAt(_clock.NowMs).Ms, 2950, 3000);
    }

    [Fact]
    public async Task Musicas_e_saltos_reaproveitam_a_mesma_memoria()
    {
        for (var i = 0; i < 24; i++)
        {
            if (i % 3 == 0)
            {
                await _player.LoadAsync(new CountingSound(10));
                _player.Play();
            }
            else
            {
                await _player.SeekAsync(i * 300);
            }

            _backend.Advance(200);
            Assert.Equal(CountingSound.ValueAt(_player.PositionAt(_clock.NowMs).Ms), Heard(_clock.NowMs), 0.002);
            await Task.Delay(130);
        }

        // Um tocando, um chegando e, no pior caso, um que ainda não foi devolvido.
        Assert.InRange(_player.Rings.Created, 1, 4);
    }

    [Fact]
    public async Task Trocar_de_musica_e_descarregar_silencia()
    {
        await _player.LoadAsync(new CountingSound(10));
        _player.Play();
        _backend.Advance(300);
        await _player.LoadAsync(new CountingSound(20), startMs: 5000);
        _backend.Advance(100);
        Assert.Equal(new SongPosition(5000, false), _player.PositionAt(_clock.NowMs));
        _player.Play();
        _backend.Advance(100);

        _player.Unload();
        _backend.Advance(200);
        Assert.Equal(0, Heard(_clock.NowMs));
        Assert.Equal((false, false), (_player.IsLoaded, _player.IsPlaying));
        Assert.False(_player.HasEnded);
    }

    public void Dispose()
    {
        _stream.Dispose();
        _player.Dispose();
        _backend.Dispose();
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        for (var waited = 0; !condition(); waited += 20)
        {
            Assert.True(waited < 15_000, "Demorou demais.");
            await Task.Delay(20);
        }
    }

    /// <summary>A amostra que saiu na caixa num instante.</summary>
    private float Heard(double timeMs) => Around(timeMs, 0)[0];

    private float[] Around(double timeMs, double lengthMs)
    {
        var output = _backend.Outputs[0];
        var first = (int)((timeMs - output.RecordingStartMs) * AudioFormat.FramesPerMs);
        return Signal.Left(output.Recording.AsSpan(first * 2, Math.Max(1, (int)(lengthMs * AudioFormat.FramesPerMs)) * 2));
    }

    private static float LargestStep(float[] samples) => samples.Zip(samples.Skip(1), (a, b) => Math.Abs(b - a)).DefaultIfEmpty().Max();
}
