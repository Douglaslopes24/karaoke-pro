using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Dsp;
using KaraokePro.Audio.Playback;

namespace KaraokePro.Audio.Tests;

public sealed class DspTests
{
    [Fact]
    public void Fila_circular_entrega_tudo_em_ordem_entre_duas_linhas()
    {
        const int Total = 400_000;
        var ring = new SampleRing(1000);
        var writer = new Thread(() =>
        {
            var next = 0;
            Span<float> block = stackalloc float[37];
            while (next < Total)
            {
                var count = Math.Min(block.Length, Total - next);
                for (var i = 0; i < count; i++)
                {
                    block[i] = next + i;
                }

                next += ring.Write(block[..count]);
            }
        });
        writer.Start();

        var expected = 0;
        Span<float> read = stackalloc float[53];
        while (expected < Total)
        {
            var count = ring.Read(read);
            for (var i = 0; i < count; i++)
            {
                Assert.Equal(expected++, read[i]);
            }
        }

        writer.Join();
        Assert.Equal((0, 1024), (ring.Available, ring.Capacity));
    }

    [Fact]
    public void Limitador_segura_os_picos_e_nao_mexe_no_resto()
    {
        var quiet = Signal.Sine(440, 0.5, 0.2);
        var processed = quiet.ToArray();
        new Limiter().Process(processed);
        // Só o atraso de dois milissegundos.
        Assert.Equal(quiet[2000], processed[2000 + 192], 0.0001);

        var loud = Signal.Sine(440, 2.5, 0.5);
        new Limiter().Process(loud);
        Assert.InRange(loud.Max(Math.Abs), 0.9f, 0.9701f);
        // Sem achatar a onda: continua um tom puro na mesma frequência.
        Assert.Equal(440, Signal.Frequency(Signal.Left(loud.AsSpan(9600))), 0.5);
    }

    [Fact]
    public void Limitador_nunca_deixa_passar_valores_invalidos()
    {
        float[] broken = [float.NaN, 1, float.PositiveInfinity, 0, 0.2f, 0.2f, .. new float[400]];
        new Limiter().Process(broken);
        Assert.All(broken, s => Assert.InRange(s, -1, 1));
    }

    [Theory]
    [InlineData(-23, -23)]
    [InlineData(-33, -33)]
    public void Volume_percebido_segue_a_norma(double dbfs, double lufs)
    {
        // Ensaio 1 da EBU Tech 3341: 1 kHz em estéreo a -23 dBFS mede -23 LUFS.
        var meter = new LoudnessMeter();
        meter.Add(Signal.Sine(1000, Math.Pow(10, dbfs / 20), 5));
        Assert.Equal(lufs, meter.Integrated!.Value, 0.1);
    }

    [Fact]
    public void Silencio_nao_tem_volume_e_pausas_nao_puxam_a_media()
    {
        var meter = new LoudnessMeter();
        meter.Add(new float[96_000]);
        Assert.Null(meter.Integrated);
        meter.Add(Signal.Sine(1000, 0.1, 5));
        meter.Add(new float[96_000 * 10]);
        Assert.Equal(-20, meter.Integrated!.Value, 0.3);
    }

    [Theory]
    [InlineData(-9, 0.99, -8)]
    [InlineData(-30, 0.9, 3.92)]
    [InlineData(-40, 0.1, 9)]
    [InlineData(-17, 0.5, 0)]
    public void Correcao_de_volume_respeita_os_picos(double lufs, double peak, double expected) => Assert.Equal(expected, SongAnalyzer.GainFor(lufs, peak), 0.01);

    [Theory]
    [InlineData(0)]
    [InlineData(23)]
    [InlineData(-31)]
    [InlineData(47)]
    public void A_afinacao_da_gravacao_aparece_apesar_da_bateria(double cents)
        => Assert.Equal(cents, Tuning(Band(cents, drums: 0.35))!.Value, 2.0);

    [Fact]
    public void Ruido_batida_e_silencio_nao_tem_afinacao()
    {
        Assert.Null(Tuning(new float[96_000 * 4]));
        Assert.Null(Tuning(Band(0, drums: 0.5, notes: 0)));
        var random = new Random(4);
        Assert.Null(Tuning([.. Enumerable.Range(0, 96_000 * 10).Select(_ => (float)(random.NextDouble() - 0.5))]));
    }

    [Fact]
    public void Filtros_fazem_o_que_prometem()
    {
        Assert.Equal(0.01, Response(BiquadCoefficients.HighPass(48000, 100), 10), 0.003);
        Assert.Equal(1, Response(BiquadCoefficients.HighPass(48000, 100), 2000), 0.01);
        Assert.Equal(1, Response(BiquadCoefficients.LowPass(48000, 8000), 200), 0.01);
        Assert.Equal(2, Response(BiquadCoefficients.Peak(48000, 1000, 6.02, 1), 1000), 0.02);
        Assert.Equal(2, Response(BiquadCoefficients.LowShelf(48000, 200, 6.02), 20), 0.05);
        Assert.Equal(1, Response(BiquadCoefficients.LowShelf(48000, 200, 6.02), 5000), 0.02);
        Assert.Equal(0.5, Response(BiquadCoefficients.HighShelf(48000, 4000, -6.02), 18000), 0.02);
        Assert.Equal(1, Response(BiquadCoefficients.HighShelf(48000, 4000, -6.02), 200), 0.02);
    }

    [Fact]
    public void Linha_do_tempo_filtra_o_tremor_do_driver_e_segue_a_placa()
    {
        var random = new Random(7);
        var timeline = new StreamTimeline(AudioFormat.SampleRate);
        double last = 0, worst = 0;
        for (var i = 0; i < 2000; i++)
        {
            // Placa 100 ppm mais lenta que o relógio, com medidas que tremem 4 ms.
            var real = 5000 + (i * 10 * 1.0001);
            var start = timeline.Next(real + (random.NextDouble() * 8) - 4, 480);
            if (i > 300)
            {
                worst = Math.Max(worst, Math.Abs(start - real));
                Assert.InRange(start - last, 9.7, 10.3);
            }

            last = start;
        }

        Assert.InRange(worst, 0, 1.2);
        // Um salto de verdade é aceito na hora.
        Assert.Equal(90_000, timeline.Next(90_000, 480));
    }

    private static double? Tuning(float[] stereo)
    {
        var meter = new TuningMeter();
        foreach (var block in stereo.Chunk(5000))
        {
            meter.Add(block);
        }

        return meter.Cents;
    }

    /// <summary>Doze segundos de acordes com harmônicos, uma melodia por cima e batidas de ruído.</summary>
    private static float[] Band(double cents, double drums, double notes = 0.1)
    {
        int[][] chords = [[45, 57, 60, 64], [50, 57, 62, 65], [43, 55, 59, 62], [48, 55, 60, 64]];
        int[] melody = [69, 72, 76, 74, 71, 72, 69, 67];
        var random = new Random(9);
        var stereo = new float[48_000 * 2 * 12];
        for (var i = 0; i < stereo.Length / 2; i++)
        {
            var seconds = i / 48_000.0;
            var sum = 0.0;
            foreach (var midi in chords[(int)(seconds / 1.5) % 4].Append(melody[(int)(seconds / 0.375) % 8]))
            {
                var hz = 440 * Math.Pow(2, (midi - 69 + (cents / 100)) / 12);
                for (var h = 1; h <= 6; h++)
                {
                    sum += Math.Sin(Math.Tau * hz * h * seconds) / h;
                }
            }

            var beat = Math.Exp(-(seconds % 0.375) * 18) * (random.NextDouble() - 0.5);
            stereo[i * 2] = stereo[(i * 2) + 1] = (float)((sum * notes) + (beat * drums));
        }

        return stereo;
    }

    private static double Response(BiquadCoefficients coefficients, double hertz)
    {
        var filter = new Biquad(coefficients);
        var peak = 0.0;
        for (var i = 0; i < 48_000; i++)
        {
            var value = filter.Process(Math.Sin(2 * Math.PI * hertz * i / 48_000));
            peak = i > 24_000 ? Math.Max(peak, Math.Abs(value)) : 0;
        }

        return peak;
    }
}
