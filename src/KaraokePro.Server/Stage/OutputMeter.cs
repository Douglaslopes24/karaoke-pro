using System.Threading.Channels;
using KaraokePro.Audio.Playback;
using KaraokePro.Core.Devices;
using KaraokePro.Server.Realtime;
using KaraokePro.Server.Security;

namespace KaraokePro.Server.Stage;

/// <summary>Mede o que sai nas caixas, só enquanto alguma tela mostra.</summary>
public sealed class OutputMeter : BackgroundService
{
    private const int EveryMs = 50;

    private readonly RealtimeHub _hub;
    private readonly AudioOutput _output;
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    public OutputMeter(RealtimeHub hub, AudioOutput output)
    {
        (_hub, _output) = (hub, output);
        hub.DefineTopic(Topics.OutputLevel, new AccessRule(DeviceRole.Operator, AllowDisplay: false), () => null);
        hub.AudienceChanged += () => _wake.Writer.TryWrite(true);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (true)
            {
                if (_hub.HasSubscribers(Topics.OutputLevel))
                {
                    await Task.Delay(EveryMs, stoppingToken);
                    var level = _output.TakeLevel();
                    _hub.PublishLive(Topics.OutputLevel, new { peakDb = Math.Round(level.PeakDb, 1), heldDb = Math.Round(level.HeldDb, 1) });
                }
                else
                {
                    await _wake.Reader.ReadAsync(stoppingToken);

                    // O que soou antes de alguém olhar não interessa mais.
                    _output.TakeLevel();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Encerramento normal.
        }
    }
}
