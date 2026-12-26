using KaraokePro.Core.Microphones;
using KaraokePro.Core.People;
using KaraokePro.Core.Queue;
using KaraokePro.Core.Settings;

namespace KaraokePro.Core.Tests;

public sealed class MicrophoneTests
{
    private static readonly MicrophoneProfile[] Two = [Profile("m1"), Profile("m2")];

    [Fact]
    public void Sem_nada_pedido_vale_a_ordem()
    {
        Assert.Equal(["m1"], Assign(SingingMode.Solo, Two, Singer(1)));
        Assert.Equal(["m1", "m2"], Assign(SingingMode.Duet, Two, Singer(1), Singer(2)));
    }

    [Fact]
    public void Vale_primeiro_o_pedido_depois_o_microfone_da_pessoa()
    {
        Assert.Equal(["m2", "m1"], Assign(SingingMode.Duet, Two, Singer(1), Singer(2, "m1")));

        MicrophoneProfile[] owned = [Profile("m1", owner: 7), Profile("m2"), Profile("m3", owner: 8)];
        Assert.Equal(["m3"], Assign(SingingMode.Solo, owned, Singer(8)));

        // Quem não tem microfone próprio usa o que não é de ninguém antes de usar o de outra pessoa.
        Assert.Equal(["m2"], Assign(SingingMode.Solo, owned, Singer(1)));
        Assert.Equal(["m2", "m1"], Assign(SingingMode.Duel, owned, Singer(1), Singer(2)));
        Assert.Equal(["m1", "m3"], Assign(SingingMode.Duet, owned, Singer(7), Singer(8)));

        // O pedido ganha até do dono.
        Assert.Equal(["m1", "m2"], Assign(SingingMode.Duet, owned, Singer(1, "m1"), Singer(7)));
    }

    [Fact]
    public void Com_menos_microfones_que_cantores_eles_dividem()
    {
        Assert.Equal(["m1", "m1"], Assign(SingingMode.Duet, [Profile("m1")], Singer(1), Singer(2)));

        // Os dois pediram o mesmo: é o que querem, mesmo com outro sobrando.
        Assert.Equal(["m2", "m2"], Assign(SingingMode.Duet, Two, Singer(1, "m2"), Singer(2, "m2")));
    }

    [Fact]
    public void Um_de_cada_vez_so_quem_esta_na_vez_tem_microfone()
    {
        Assert.Equal(["m1", null], MicrophonePlan.AssignTurn(0, [Singer(1), Singer(2)], [Profile("m1")]));
        Assert.Equal([null, "m1"], MicrophonePlan.AssignTurn(1, [Singer(1), Singer(2)], [Profile("m1")]));

        // Havendo mais de um, cada um usa o que usaria sozinho: o que pediu ou o seu.
        Assert.Equal([null, "m2"], MicrophonePlan.AssignTurn(1, [Singer(1), Singer(2, "m2")], Two));
        Assert.Equal([null, "m2"], MicrophonePlan.AssignTurn(1, [Singer(1), Singer(8)], [Profile("m1"), Profile("m2", owner: 8)]));
        Assert.Equal([null, null], MicrophonePlan.AssignTurn(1, [Singer(1), Singer(2)], []));
    }

    [Fact]
    public void Grupo_canta_num_microfone_so()
    {
        Assert.Equal(["m1", "m1", "m1"], Assign(SingingMode.Group, Two, Singer(1), Singer(2), Singer(3)));
        Assert.Equal(["m2", "m2", "m2"], Assign(SingingMode.Group, Two, Singer(1), Singer(2, "m2"), Singer(3)));
    }

    [Fact]
    public void Microfone_pedido_que_nao_existe_mais_e_trocado_por_um_que_existe()
    {
        Assert.Equal(["m1"], Assign(SingingMode.Solo, Two, Singer(1, "sumiu")));
        Assert.Equal([null, null], Assign(SingingMode.Duet, [], Singer(1), Singer(2)));
    }

    [Fact]
    public void Sem_ninguem_escalado_vale_o_primeiro_microfone_sem_dono()
    {
        Assert.Equal(["m1"], Assign(SingingMode.Solo, Two));
        Assert.Equal(["m2"], Assign(SingingMode.Solo, [Profile("m1") with { ParticipantId = 7 }, Profile("m2")]));
        Assert.Equal(["m1"], Assign(SingingMode.Solo, [Profile("m1") with { ParticipantId = 7 }]));
        Assert.Equal([null], Assign(SingingMode.Solo, []));
    }

    [Fact]
    public void Perfis_sao_gravados_inteiros_e_trazidos_para_dentro_dos_limites()
    {
        using var folder = new TempFolder();
        var database = folder.CreateDatabase();
        using var settings = new SettingsStore(database);
        var changes = 0;
        settings.Changed += _ => changes++;
        var delay = new MeasuredDelay("tv", "TV da sala", 132.4, 0.8, new DateTimeOffset(2026, 12, 25, 20, 0, 0, TimeSpan.Zero));
        var profile = Profile("m1", owner: 3) with { GainDb = 99, Volume = 300, Channel = -2, Name = "  ", Delays = [delay, delay with { TotalMs = 1 }] };

        settings.Update<MicrophoneSettings>(_ => new MicrophoneSettings { Microphones = [profile, profile, Profile("m2") with { GainDb = double.NaN }] });
        settings.Update<MicrophoneSettings>(s => s with { Microphones = [.. s.Microphones] });

        Assert.Equal(1, changes);
        settings.SaveRest();
        var read = new SettingsStore(database).Get<MicrophoneSettings>().Microphones;
        Assert.Equal(2, read.Count);
        Assert.Equal(("Microfone 1", 40, 100, 0, 3L), (read[0].Name, read[0].GainDb, read[0].Volume, read[0].Channel, read[0].ParticipantId!.Value));
        Assert.Equal([delay], read[0].Delays);
        Assert.Equal(0, read[1].GainDb);
    }

    private static IReadOnlyList<string?> Assign(SingingMode mode, MicrophoneProfile[] ready, params Singer[] singers) => MicrophonePlan.Assign(mode, singers, ready);

    private static MicrophoneProfile Profile(string id, long? owner = null) => new() { Id = id, Name = id, DeviceId = "usb", DeviceName = "Microfone USB", ParticipantId = owner };

    private static Singer Singer(long id, string? microphone = null) => new(new Participant(id, $"P{id}", 0, null, "teste"), microphone);
}
