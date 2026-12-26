using KaraokePro.Audio.Capture;
using KaraokePro.Audio.Devices;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Library;
using KaraokePro.Core.Time;
using KaraokePro.Server.Microphones;
using KaraokePro.Server.Stage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace KaraokePro.Server.Tests;

/// <summary>Um servidor de verdade numa sala simulada: a caixa de som, os microfones e o relógio obedecem ao teste.</summary>
public abstract class SimulatedRoom : IAsyncLifetime
{
    protected const double StartMs = 50_000;

    protected static readonly VirtualSound Silence = new((_, _) => 0);

    private readonly ManualClock _clock = new(StartMs);
    private readonly string _folder = Directory.CreateTempSubdirectory("karaokepro-sala-").FullName;

    protected VirtualBackend Sound { get; private set; } = null!;

    protected TestServer Server { get; private set; } = null!;

    protected TestClient Panel { get; private set; } = null!;

    protected TestClient Tablet { get; private set; } = null!;

    protected StageState Stage => Server.Get<StageService>().State;

    /// <summary>Guardar tudo o que sai na caixa ocupa 23 MB por minuto.</summary>
    protected virtual bool KeepsRecording => true;

    public async Task InitializeAsync()
    {
        CreateSongs(Directory.CreateDirectory(Path.Combine(_folder, "musicas")).FullName);
        await StartAsync();
    }

    public async Task DisposeAsync()
    {
        await StopAsync();
        Directory.Delete(_folder, recursive: true);
    }

    protected abstract void CreateSongs(string folder);

    protected async Task StartAsync(Action<VirtualBackend>? devices = null)
    {
        Sound = new VirtualBackend(_clock) { Record = KeepsRecording };
        Sound.Add("caixa", isDefault: true);
        devices?.Invoke(Sound);
        Server = await TestServer.StartAsync(_folder, configure: services =>
        {
            services.AddSingleton<IMonotonicClock>(_clock);
            services.AddSingleton<IAudioBackend>(Sound);
            services.AddSingleton(p => new MicrophoneBank(Sound, _clock, p.GetRequiredService<Audio.Voice.EchoReference>(), NullLogger<MicrophoneBank>.Instance) { CloseAfter = TimeSpan.FromMilliseconds(100) });
        });
        Panel = await Server.PairAsync(DeviceRole.Admin, "Painel", DeviceKind.Computer);
        Tablet = await Server.PairAsync();
        await Server.UntilAsync(() => Sound.Outputs.Count == 1, "a saída de som");
    }

    protected async Task StopAsync()
    {
        Panel.Dispose();
        Tablet.Dispose();
        await Server.DisposeAsync();
    }

    protected MicrophoneState? State(string id) => Server.Get<MicrophoneBank>().Statuses.GetValueOrDefault(id)?.State;

    protected IReadOnlyList<string?> OnStage() => Server.Get<MicrophoneService>().OnStage!.Microphones;

    /// <summary>O mais forte que saiu na caixa há pouco.</summary>
    protected float PeakOfLast(int ms) => Sound.Outputs[0].Recording.AsSpan()[^(ms * 96)..].ToArray().Max(Math.Abs);

    protected long SongId(string title) => Server.Get<SongRepository>().Search(new SongQuery { Limit = 100 }).Items.Single(s => s.Title == title).Id;

    /// <summary>Cadastra um canal de um dispositivo já ligado.</summary>
    protected async Task<string> AddAsync(string device, int channel = 0)
    {
        var id = (await Panel.PostAsync("/api/microphones", new { deviceId = device, channel })).GetProperty("id").GetString()!;
        await Server.UntilAsync(() => State(id) is not null, "o microfone ser reconhecido");
        return id;
    }

    protected async Task<long> AddPersonAsync(string name) => (await Tablet.PostAsync("/api/participants", new { name })).GetProperty("id").GetInt64();

    /// <summary>Faz o tempo andar no passo em que a análise das vozes acompanha.</summary>
    protected async Task AdvanceAsync(double ms)
    {
        const double StepMs = 200;
        for (var left = ms; left > 0; left -= StepMs)
        {
            await StepAsync(Math.Min(StepMs, left));
        }

        // Os medidores e a nota são lidos no tempo real.
        await Task.Delay(120);
    }

    /// <summary>Um passo curto, que só termina quando as vozes dele foram analisadas.</summary>
    protected async Task StepAsync(double ms)
    {
        var microphones = Server.Get<MicrophoneBank>();
        Sound.Advance(ms);
        while (microphones.Microphones.Any(m => m.WaitingBlocks > 0))
        {
            await Task.Delay(1);
        }
    }

    /// <summary>O computador dorme: o relógio anda e mais nada.</summary>
    protected void Sleep(TimeSpan time) => _clock.Advance(time.TotalMilliseconds);

    protected async Task<T> WhileAdvancingAsync<T>(Task<T> request)
    {
        while (!request.IsCompleted)
        {
            Sound.Advance(20);
            await Task.Delay(1);
        }

        return await request;
    }

    protected async Task UntilStageAsync(StagePhase phase)
    {
        for (var i = 0; i < 1500 && Stage.Phase != phase; i++)
        {
            await StepAsync(100);
            await Task.Delay(5);
        }

        Assert.Equal(phase, Stage.Phase);
    }
}
