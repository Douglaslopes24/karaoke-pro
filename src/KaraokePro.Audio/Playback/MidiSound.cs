using KaraokePro.Core.Music;
using MeltySynth;

namespace KaraokePro.Audio.Playback;

/// <summary>O banco de instrumentos (SoundFont) que toca os arquivos MIDI e KAR, aberto na primeira vez.</summary>
public sealed class SoundFontStore(params string[] folders)
{
    private readonly Lock _lock = new();
    private SoundFont? _font;

    public bool IsAvailable => _font is not null || Find() is not null;

    /// <exception cref="SongSoundException">Não há banco de instrumentos.</exception>
    public SoundFont Get()
    {
        lock (_lock)
        {
            if (_font is not null)
            {
                return _font;
            }

            var path = Find() ?? throw new SongSoundException("Falta o banco de instrumentos (SoundFont) que toca músicas MIDI.");
            try
            {
                return _font = new SoundFont(path);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
            {
                throw new SongSoundException($"O banco de instrumentos {Path.GetFileName(path)} não pôde ser aberto.", error);
            }
        }
    }

    // Um banco colocado pelo dono na pasta de dados vem antes do que acompanha o programa.
    private string? Find() => folders.Where(Directory.Exists).SelectMany(f => Directory.EnumerateFiles(f, "*.sf2").Order()).FirstOrDefault();
}

/// <summary>Volume da melodia guia nos arquivos MIDI, de 0 a 1; pode mudar com a música tocando.</summary>
public sealed class GuideVolume
{
    private float _value = 1;

    public float Value
    {
        get => Volatile.Read(ref _value);
        set => Volatile.Write(ref _value, Math.Clamp(value, 0, 1));
    }
}

/// <summary>MIDI e KAR tocados pelo sintetizador, sem depender dos instrumentos do Windows.</summary>
public sealed class MidiSound(SoundFontStore fonts, string path, GuideVolume guide) : ISongSound
{
    public IAudioSource Open(double startMs)
    {
        MidiSong song;
        try
        {
            song = MidiSong.Read(path);
        }
        catch (Exception error) when (error is IOException or FormatException or UnauthorizedAccessException)
        {
            throw new SongSoundException("O arquivo MIDI não pôde ser aberto.", error);
        }

        var melody = MidiKaraokeReader.Read(song).MelodyChannels.ToHashSet();
        return new Source(new Synthesizer(fonts.Get(), new SynthesizerSettings(AudioFormatRate)) { MasterVolume = 1 }, song, melody, guide, startMs);
    }

    private const int AudioFormatRate = Devices.AudioFormat.SampleRate;

    private sealed class Source : IAudioSource
    {
        private const int Step = 64;
        private const double StepMs = Step * 1000.0 / AudioFormatRate;
        private const double LongestTailMs = 3000;

        private readonly Synthesizer _synth;
        private readonly IReadOnlyList<MidiMessage> _messages;
        private readonly HashSet<(int, int)> _melody;
        private readonly GuideVolume _guide;
        private readonly float[] _left = new float[Step];
        private readonly float[] _right = new float[Step];
        private double _timeMs;
        private int _next;
        private int _pending;

        public Source(Synthesizer synth, MidiSong song, HashSet<(int, int)> melody, GuideVolume guide, double startMs)
        {
            _synth = synth;
            _messages = song.Messages;
            _melody = melody;
            _guide = guide;
            // Instrumentos, volumes e efeitos definidos antes do ponto de partida continuam valendo.
            for (; _next < _messages.Count && _messages[_next].TimeMs < startMs; _next++)
            {
                var message = _messages[_next];
                if (message.Command is not (0x80 or 0x90))
                {
                    _synth.ProcessMidiMessage(message.Channel, message.Command, message.Data1, message.Data2);
                }
            }

            _timeMs = startMs;
        }

        public int Read(Span<float> stereo)
        {
            var frames = 0;
            while (frames < stereo.Length / 2)
            {
                if (_pending == 0 && !RenderStep())
                {
                    break;
                }

                var count = Math.Min(_pending, (stereo.Length / 2) - frames);
                for (var i = 0; i < count; i++)
                {
                    stereo[(frames + i) * 2] = _left[Step - _pending + i];
                    stereo[((frames + i) * 2) + 1] = _right[Step - _pending + i];
                }

                _pending -= count;
                frames += count;
            }

            return frames;
        }

        public void Dispose()
        {
        }

        private bool RenderStep()
        {
            var last = _messages.Count > 0 ? _messages[^1].TimeMs : 0;
            if (_next >= _messages.Count && (_synth.ActiveVoiceCount == 0 || _timeMs > last + LongestTailMs))
            {
                return false;
            }

            for (; _next < _messages.Count && _messages[_next].TimeMs < _timeMs + StepMs; _next++)
            {
                Send(_messages[_next]);
            }

            _synth.Render(_left, _right);
            _timeMs += StepMs;
            _pending = Step;
            return true;
        }

        private void Send(MidiMessage message)
        {
            int velocity = message.Data2;
            if (message.Command == 0x90 && velocity > 0 && _melody.Contains((message.Track, message.Channel)))
            {
                velocity = (int)Math.Round(velocity * _guide.Value);
                if (velocity == 0)
                {
                    return;
                }
            }

            _synth.ProcessMidiMessage(message.Channel, message.Command, message.Data1, velocity);
        }
    }
}
