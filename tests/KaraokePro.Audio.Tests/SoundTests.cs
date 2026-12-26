using System.Diagnostics;
using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Playback;
using KaraokePro.Core.Media;
using KaraokePro.Tests;
using KaraokePro.Tools;

namespace KaraokePro.Audio.Tests;

/// <summary>Decodificação de verdade: FFmpeg e sintetizador.</summary>
public sealed class SoundTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("karaokepro-som-").FullName;

    [Fact]
    public void Ffmpeg_converte_qualquer_frequencia_e_canais()
    {
        var wav = Path.Combine(_folder, "tom.wav");
        SampleFiles.Wav(wav, 3, hertz: 330, rate: 22050);

        var samples = Signal.Left(Signal.ReadAll(new FfmpegSound(Signal.Tools, wav, followVideo: false).Open(0)));
        Assert.Equal(3 * AudioFormat.SampleRate, samples.Length, 100.0);
        Assert.Equal(330, Signal.Frequency(samples), 0.5);

        // Do meio em diante sobra só o resto.
        var rest = Signal.Left(Signal.ReadAll(new FfmpegSound(Signal.Tools, wav, followVideo: false).Open(2250)));
        Assert.Equal(0.75 * AudioFormat.SampleRate, rest.Length, 200.0);
    }

    [Theory]
    [InlineData("mp3", "libmp3lame")]
    [InlineData("flac", "flac")]
    [InlineData("m4a", "aac")]
    [InlineData("ogg", "libvorbis")]
    public async Task Formatos_comprimidos_tocam_com_a_duracao_certa(string extension, string codec)
    {
        var path = Path.Combine(_folder, "musica." + extension);
        SampleFiles.Ffmpeg("-f", "lavfi", "-i", "sine=frequency=500:duration=4", "-c:a", codec, path);

        var measure = SongAnalyzer.Measure(new FfmpegSound(Signal.Tools, path, followVideo: false));
        Assert.Equal(4000, measure.DurationMs, 80.0);
        Assert.NotNull(measure.GainDb);
        Assert.Equal(4000, (await Signal.Tools.ProbeAsync(path))!.DurationMs, 100.0);
    }

    [Fact]
    public async Task Som_do_video_segue_a_linha_de_tempo_da_imagem()
    {
        // O áudio começa meio segundo depois da imagem, como acontece em muitos MKV.
        var path = Path.Combine(_folder, "clipe.mkv");
        SampleFiles.Ffmpeg("-f", "lavfi", "-i", "color=black:size=64x64:rate=10:duration=3", "-itsoffset", "0.5", "-f", "lavfi", "-i", "sine=frequency=500:duration=2", "-c:v", "libvpx", "-c:a", "libopus", path);

        var samples = Signal.Left(Signal.ReadAll(new FfmpegSound(Signal.Tools, path, followVideo: true).Open(0)));
        Assert.InRange(Signal.Rms(samples.AsSpan(0, 22_000)), 0, 0.001);
        Assert.InRange(Signal.Rms(samples.AsSpan(26_000, 20_000)), 0.05, 0.2);

        var info = (await Signal.Tools.ProbeAsync(path))!;
        Assert.Equal(("vp8", "opus", 64), (info.VideoCodec, info.AudioCodec, info.Width));
    }

    [Fact]
    public void Arquivo_danificado_ou_ausente_diz_o_motivo()
    {
        var path = Path.Combine(_folder, "quebrado.mp3");
        File.WriteAllBytes(path, new byte[5000]);
        Assert.Contains("danificado", Assert.Throws<SongSoundException>(() => Signal.ReadAll(new FfmpegSound(Signal.Tools, path, false).Open(0))).Message, StringComparison.Ordinal);
        Assert.Contains("não está mais", Assert.Throws<SongSoundException>(() => new FfmpegSound(Signal.Tools, path + "x", false).Open(0)).Message, StringComparison.Ordinal);
        Assert.Contains("FFmpeg", Assert.Throws<SongSoundException>(() => new FfmpegSound(new MediaTools(null, null), path, false).Open(0)).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Leitura_interrompida_no_meio_nao_se_passa_pelo_fim_da_musica(bool isDecoderKilled)
    {
        var path = Path.Combine(_folder, "longa.wav");
        SampleFiles.Wav(path, 60);
        if (!isDecoderKilled)
        {
            // O disco falha. O FFmpeg só comenta o erro e termina como se tudo tivesse dado certo.
            SampleFiles.CutShort(path, 3);
        }

        using var source = new FfmpegSound(Signal.Tools, path, followVideo: false).Open(0);
        var block = new float[48_000];
        Assert.Equal(24_000, source.Read(block));
        if (isDecoderKilled)
        {
            using var decoder = Process.GetProcessById(((FfmpegSound.Source)source).ProcessId);
            decoder.Kill();
        }

        var frames = 24_000;
        var error = Assert.Throws<SongSoundException>(() =>
        {
            while (source.Read(block) is > 0 and var read)
            {
                frames += read;
            }
        });
        Assert.Contains("parou de ser lido", error.Message, StringComparison.Ordinal);
        Assert.InRange(frames, 24_000, isDecoderKilled ? 59 * AudioFormat.SampleRate : 3 * AudioFormat.SampleRate);
    }

    [Fact]
    public void Midi_toca_na_afinacao_certa_e_comeca_de_qualquer_ponto()
    {
        var path = Path.Combine(_folder, "escala.mid");
        File.WriteAllBytes(path, OneNoteEverySecond(69, 72, 76));
        var sound = new MidiSound(Font(), path, new GuideVolume());

        var samples = Signal.Left(Signal.ReadAll(sound.Open(0)));
        Assert.Equal(440, Signal.Frequency(samples.AsSpan(12_000, 24_000)), 1.0);
        Assert.Equal(523.25, Signal.Frequency(samples.AsSpan(60_000, 24_000)), 1.0);

        var last = Signal.Left(Signal.ReadAll(sound.Open(2000)));
        Assert.Equal(659.26, Signal.Frequency(last.AsSpan(12_000, 24_000)), 1.0);
    }

    [Fact]
    public void Melodia_guia_pode_ser_desligada_sem_calar_a_banda()
    {
        var path = Path.Combine(_folder, "canção.kar");
        File.WriteAllBytes(path, SampleFiles.Karaoke(repeat: 1));
        var guide = new GuideVolume();
        var full = Signal.Rms(Signal.ReadAll(new MidiSound(Font(), path, guide).Open(0)));
        guide.Value = 0;
        var band = Signal.Rms(Signal.ReadAll(new MidiSound(Font(), path, guide).Open(0)));

        Assert.True(band > 0.001);
        Assert.True(full > band * 1.2, $"Com a guia {full:0.000}, sem ela {band:0.000}");
    }

    [Fact]
    public void Sem_banco_de_instrumentos_o_midi_explica_o_que_falta()
    {
        var path = Path.Combine(_folder, "a.mid");
        File.WriteAllBytes(path, OneNoteEverySecond(60));
        var fonts = new SoundFontStore(Path.Combine(_folder, "nada"));
        Assert.False(fonts.IsAvailable);
        Assert.Contains("banco de instrumentos", Assert.Throws<SongSoundException>(() => new MidiSound(fonts, path, new GuideVolume()).Open(0)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Capa_grande_e_reduzida()
    {
        var big = Path.Combine(_folder, "capa.png");
        SampleFiles.Ffmpeg("-f", "lavfi", "-i", "testsrc=size=1600x1200:duration=1:rate=1", "-frames:v", "1", big);
        var small = await Signal.Tools.ShrinkImageAsync(await File.ReadAllBytesAsync(big), 512);
        Assert.InRange(small!.Length, 2000, 80_000);
        Assert.Null(await Signal.Tools.ShrinkImageAsync(new byte[300], 512));
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static byte[] OneNoteEverySecond(params int[] keys)
    {
        var midi = new MidiWriter();
        var track = midi.AddTrack("Notas");
        track.Tempo(0, 60);
        for (var i = 0; i < keys.Length; i++)
        {
            track.Note(i, 0.95, 0, keys[i], 110);
        }

        return midi.ToArray();
    }

    private SoundFontStore Font()
    {
        var path = Path.Combine(_folder, "teste.sf2");
        if (!File.Exists(path))
        {
            TinySoundFont.Write(path);
        }

        return new SoundFontStore(_folder);
    }
}
