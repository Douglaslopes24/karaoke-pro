using KaraokePro.Core.Devices;
using KaraokePro.Core.Performances;
using KaraokePro.Core.Queue;
using KaraokePro.Server.Realtime;
using KaraokePro.Server.Stage;

namespace KaraokePro.Server.Tests;

/// <summary>Uma noite de tropeços. O que cada um causa é conferido em outros testes; aqui, que ele fica para trás.</summary>
public sealed class NightTests : SingingRoom
{
    protected override bool KeepsRecording => false;

    [Fact]
    public async Task Depois_de_cada_tropeco_a_mesma_voz_tira_a_mesma_nota()
    {
        await StopAsync();
        await StartAsync(Equip);
        await AddAsync("usb");
        var (ana, rui) = (await AddPersonAsync("Ana"), await AddPersonAsync("Rui"));
        await Tablet.PatchAsync("/api/settings/stage", new { announceSeconds = 1, resultsSeconds = 3 });
        var first = await SungAsync(ana);

        (string Name, Func<Task> Happen)[] night =
        [
            ("pausa longa no meio", async () =>
            {
                await BeginAsync(ana);
                await Tablet.PostAsync("/api/stage/pause");
                await AdvanceAsync(9000);
                await Tablet.PostAsync("/api/stage/play");
                Assert.Equal(first, Total(await ResultAsync()), 0.6);
            }),
            ("música pulada", async () =>
            {
                await BeginAsync(ana);
                await Tablet.PostAsync("/api/stage/skip", new { take = Stage.Take });
            }),
            ("microfone que cai e volta", async () =>
            {
                await BeginAsync(ana);
                Sound.Remove("usb");
                await AdvanceAsync(3000);
                Sound.AddMicrophone("usb", Sings(FirstPart, 12), "usb");
                Assert.NotEqual(Confidence.Reliable, (await ResultAsync()).Voices[0].Confidence);
            }),
            ("duelo com um segundo microfone, que depois sai da mesa", async () =>
            {
                Sound.AddMicrophone("outro", Sings(SecondPart), "outro");
                var other = await AddAsync("outro");
                await SingAsync("Duas vozes", "duet", "parts", ana, rui);
                Assert.Equal([Confidence.Reliable, Confidence.Reliable], (await ResultAsync()).Voices.Select(v => v.Confidence));
                await Panel.DeleteAsync($"/api/microphones/{other}");
                Sound.Remove("outro");
            }),
            ("cabo da caixa trocado no meio da música", async () =>
            {
                await BeginAsync(ana);
                Sound.Add("tv", isDefault: true);
                Sound.Remove("caixa");
                await Server.UntilAsync(() => Sound.Outputs is [{ Device.Id: "tv" }], "a troca de saída");
                await UntilStageAsync(StagePhase.Results);
            }),
            ("computador que dormiu com a música tocando", async () =>
            {
                await BeginAsync(ana);
                Sleep(TimeSpan.FromHours(7));
                await UntilStageAsync(StagePhase.Paused);
                await Tablet.PostAsync("/api/stage/stop");
            }),
            ("arquivo que sumiu da pasta", async () =>
            {
                var failed = new TaskCompletionSource();
                Server.Get<StageService>().SongFailed += (_, _) => failed.TrySetResult();
                File.Move(Path.Combine(Server.Music, "Banda - Sem melodia.wav"), Path.Combine(Server.Music, "guardada.txt"));
                // Com a festa andando, quem pede uma música é atendido na hora.
                await Tablet.PostAsync("/api/queue", new { songId = SongId("Sem melodia"), singers = new[] { new { participantId = ana } } });
                await failed.Task.WaitAsync(TimeSpan.FromSeconds(10));
                File.Move(Path.Combine(Server.Music, "guardada.txt"), Path.Combine(Server.Music, "Banda - Sem melodia.wav"));
            }),
            ("programa fechado no meio da música", async () =>
            {
                await BeginAsync(ana);
                await StopAsync();
                await StartAsync(Equip);
                await Server.UntilAsync(() => Server.Get<QueueRepository>().Waiting().Count == 1, "a música voltar à fila");
                await Tablet.PostAsync("/api/stage/play");
                Assert.Equal(first, Total(await ResultAsync()), 0.6);
            }),
        ];

        foreach (var (name, happen) in night)
        {
            await happen();
            await UntilStageAsync(StagePhase.Idle);
            var total = await SungAsync(ana);
            Assert.True(Math.Abs(total - first) < 0.6, $"Depois de “{name}”, a mesma voz passou de {first} para {total}.");
            Assert.Single(Sound.Outputs);
        }

        Assert.Empty(Server.Get<QueueRepository>().Waiting());
        Assert.Equal(0, Server.Get<RealtimeHub>().ConnectionCount);
        await Server.UntilAsync(() => AdvanceUntilClosed(), "os microfones descansarem");
    }

    /// <summary>A caixa adianta e o microfone atrasa, como as placas de verdade.</summary>
    private void Equip(Audio.Devices.VirtualBackend devices)
    {
        devices.SetDrift("caixa", 150);
        devices.SetDrift("usb", -150);
        devices.AddMicrophone("usb", Sings(FirstPart, 12), "usb");
    }

    private async Task BeginAsync(long person)
    {
        await SingAsync("Escala", person);
        await AdvanceAsync(5000);
    }

    private async Task<double> SungAsync(long person)
    {
        await SingAsync("Escala", person);
        var result = await ResultAsync();
        Assert.Equal((Confidence.Reliable, 0), (result.Voices[0].Confidence, result.Voices[0].Issues.Count));
        await UntilStageAsync(StagePhase.Idle);
        return Total(result);
    }

    private static double Total(Performance performance) => performance.Voices[0].Total!.Value;

    private bool AdvanceUntilClosed()
    {
        Sound.Advance(100);
        return Sound.Inputs.Count == 0;
    }
}
