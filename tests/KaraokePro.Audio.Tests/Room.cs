using KaraokePro.Audio.Capture;
using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Playback;
using KaraokePro.Audio.Voice;
using KaraokePro.Core.Time;
using Microsoft.Extensions.Logging.Abstractions;

namespace KaraokePro.Audio.Tests;

/// <summary>Uma sala inteira com dispositivos simulados: caixa, música, microfones. O tempo só anda quando mandam.</summary>
internal sealed class Room : IDisposable
{
    private readonly Dictionary<string, List<VoiceFrame>> _frames = [];

    public Room(Action<VirtualBackend>? prepare = null)
    {
        Backend = new VirtualBackend(Clock) { Record = true };
        prepare?.Invoke(Backend);
        Backend.Add("caixa", isDefault: true);
        Output = new AudioOutput(Backend, new OutputChoice(), NullLogger<AudioOutput>.Instance);
        Player = new SongPlayer(Clock);
        Output.Attach(Player);
        Output.Attach(Tone);
        Output.Attach(Music);
        Output.Attach(Voices);
        Bank = new MicrophoneBank(Backend, Clock, Music, NullLogger<MicrophoneBank>.Instance);
        Bank.MicrophoneChanged += (microphone, isNew) =>
        {
            if (isNew)
            {
                Voices.Add(microphone.Monitor);
            }
            else
            {
                Voices.Remove(microphone.Monitor);
            }
        };
        Until(() => Output.Status.Device is not null, "a saída");
    }

    public ManualClock Clock { get; } = new(50_000);

    public VirtualBackend Backend { get; }

    public AudioOutput Output { get; }

    public SongPlayer Player { get; }

    public MusicTone Tone { get; } = new();

    public EchoReference Music { get; } = new();

    public VoiceBus Voices { get; } = new();

    public MicrophoneBank Bank { get; }

    public static void Until(Func<bool> condition, string what)
        => Assert.True(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(10)), $"Não aconteceu a tempo: {what}.");

    /// <summary>Usa estes microfones, já abertos, e passa a guardar os quadros de cada um.</summary>
    public void Use(params MicrophoneSetup[] setups)
    {
        Bank.Arrange(setups);
        Bank.Hold();
        foreach (var setup in setups.Where(s => !_frames.ContainsKey(s.Id)))
        {
            var frames = _frames[setup.Id] = [];
            Bank[setup.Id]!.FrameReady += frame =>
            {
                lock (frames)
                {
                    frames.Add(frame);
                }
            };
        }
    }

    public void UntilListening(params string[] ids)
        => Until(() => ids.All(id => Bank.Statuses.GetValueOrDefault(id)?.State == MicrophoneState.Listening), "os microfones abrirem");

    public List<VoiceFrame> Frames(string id)
    {
        lock (_frames[id])
        {
            return [.. _frames[id]];
        }
    }

    /// <summary>Faz o tempo andar, esperando a análise acompanhar.</summary>
    public void Advance(double ms)
    {
        for (var left = ms; left > 0; left -= 50)
        {
            Backend.Advance(Math.Min(50, left));
            Until(() => Bank.Microphones.All(m => m.WaitingBlocks == 0), "a análise acompanhar");
        }
    }

    public void Dispose()
    {
        Bank.Dispose();
        Player.Dispose();
        Output.Dispose();
        Backend.Dispose();
    }
}
