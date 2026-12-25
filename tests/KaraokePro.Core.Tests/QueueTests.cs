using KaraokePro.Core.Data;
using KaraokePro.Core.Library;
using KaraokePro.Core.People;
using KaraokePro.Core.Queue;
using KaraokePro.Tests;

namespace KaraokePro.Core.Tests;

public sealed class QueueTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly Database _database;
    private readonly SongRepository _songs;
    private readonly ParticipantRepository _people;
    private readonly QueueRepository _queue;
    private readonly IReadOnlyList<long> _ids;

    public QueueTests()
    {
        _database = _folder.CreateDatabase();
        _songs = new SongRepository(_database);
        _people = new ParticipantRepository(_database);
        _queue = new QueueRepository(_database, _songs);
        _ids = Samples.Fill(_songs);
    }

    [Fact]
    public void Adiciona_no_fim_ou_como_proxima_e_reordena()
    {
        var a = Add(_ids[0]);
        var b = Add(_ids[1]);
        var c = Add(_ids[2], next: true);
        Assert.Equal([c, a, b], Order());

        Assert.True(_queue.Move(b, c));
        Assert.Equal([b, c, a], Order());
        Assert.True(_queue.Move(b, null));
        Assert.Equal([c, a, b], Order());
        Assert.False(_queue.Move(999, c));
        Assert.False(_queue.Move(a, a));
    }

    [Fact]
    public void A_mesma_musica_pode_estar_varias_vezes_na_fila()
    {
        var first = Add(_ids[0]);
        var second = Add(_ids[0]);
        _queue.Remove(first);
        Assert.Equal([second], Order());
    }

    [Fact]
    public void Vai_ao_palco_e_volta_para_o_inicio_se_for_interrompida()
    {
        var a = Add(_ids[0]);
        var b = Add(_ids[1]);

        Assert.Equal(a, _queue.TakeNext()!.Id);
        Assert.Equal([b], Order());
        Assert.False(_queue.Remove(a));

        // Uma nova instância, como depois de reiniciar o servidor.
        var restarted = new QueueRepository(_database, _songs);
        Assert.Equal(a, restarted.OnStage()!.Id);
        Assert.True(restarted.ReturnOnStage());
        Assert.Equal([a, b], restarted.Waiting().Select(i => i.Id));

        _queue.TakeNext();
        _queue.FinishOnStage();
        Assert.Null(_queue.OnStage());
        Assert.Equal([b], Order());
    }

    [Fact]
    public void Pula_musica_cujo_arquivo_sumiu()
    {
        Add(_ids[0]);
        var b = Add(_ids[1]);
        _database.Write(c => c.Execute("UPDATE songs SET available = 0 WHERE id = $id", ("$id", _ids[0])));
        Assert.Equal(b, _queue.TakeNext()!.Id);
        Assert.Throws<QueueException>(() => Add(_ids[0]));
    }

    [Fact]
    public void Confere_quantas_pessoas_cada_modo_aceita()
    {
        var bia = _people.Add("Bia", "t").Id;
        var rui = _people.Add("Rui", "t").Id;
        var lia = _people.Add("Lia", "t").Id;

        Assert.Throws<QueueException>(() => Sing(SingingMode.Solo, bia, rui));
        Assert.Throws<QueueException>(() => Sing(SingingMode.Duet, bia));
        Assert.Throws<QueueException>(() => Sing(SingingMode.Duet, bia, bia));
        Assert.Throws<QueueException>(() => Sing(SingingMode.Duel, bia, rui, lia));
        Assert.Throws<QueueException>(() => Sing(SingingMode.Group, bia));
        Assert.Throws<QueueException>(() => Sing(SingingMode.Solo, 999));

        Assert.Equal(["Bia", "Rui", "Lia"], Sing(SingingMode.Group, bia, rui, lia).Singers.Select(s => s.Participant.Name));
        Assert.Empty(Sing(SingingMode.Solo).Singers);
    }

    [Fact]
    public void Dueto_segue_as_partes_escritas_na_referencia()
    {
        var bia = _people.Add("Bia", "t").Id;
        var rui = _people.Add("Rui", "t").Id;
        QueueItem Duet(long song, DuetKind? kind) => _queue.Add(new QueueRequest(song, SingingMode.Duet, kind, [new(bia), new(rui)]), "t", "T");

        Assert.Equal(DuetKind.Parts, Duet(_ids[2], null).Duet);          // duas partes escritas
        Assert.Equal(DuetKind.Together, Duet(_ids[0], null).Duet);       // uma melodia só
        Assert.Equal(DuetKind.Alternating, Duet(_ids[0], DuetKind.Alternating).Duet);
        Assert.Throws<QueueException>(() => Duet(_ids[0], DuetKind.Parts));
    }

    [Fact]
    public void So_o_duelo_pode_ser_um_de_cada_vez()
    {
        var bia = _people.Add("Bia", "t").Id;
        var rui = _people.Add("Rui", "t").Id;
        QueueItem Sing(SingingMode mode, DuetKind? kind) => _queue.Add(new QueueRequest(_ids[0], mode, kind, [new(bia), new(rui)]), "t", "T");

        Assert.Equal(DuetKind.Turns, Sing(SingingMode.Duel, DuetKind.Turns).Duet);
        Assert.Null(Sing(SingingMode.Duel, null).Duet);
        Assert.Null(Sing(SingingMode.Duel, DuetKind.Alternating).Duet);
        Assert.Null(Sing(SingingMode.Group, DuetKind.Turns).Duet);
        Assert.Throws<QueueException>(() => Sing(SingingMode.Duet, DuetKind.Turns));
    }

    [Fact]
    public void Remover_participante_tira_o_nome_da_fila_mas_nao_a_musica()
    {
        var bia = _people.Add("Bia", "t");
        var item = Sing(SingingMode.Solo, bia.Id);
        Assert.True(_people.Archive(bia.Id));
        Assert.Empty(_queue.Find(item.Id)!.Singers);
        Assert.Empty(_people.List());
        Assert.Equal("Bia", _people.Find(bia.Id)!.Name);
        Assert.NotNull(_people.Add("Bia", "t"));
    }

    [Fact]
    public void Nome_de_participante_nao_se_repete_e_as_cores_se_distribuem()
    {
        var first = _people.Add("  José   Carlos ", "t");
        Assert.Equal("José Carlos", first.Name);
        Assert.Throws<DuplicateParticipantException>(() => _people.Add("jose carlos", "t"));
        Assert.Throws<ArgumentException>(() => _people.Add("   ", "t"));

        for (var i = 0; i < 7; i++)
        {
            _people.Add($"Pessoa {i}", "t");
        }

        Assert.Equal(8, _people.List().Select(p => p.Color).Distinct().Count());
    }

    [Fact]
    public void Lista_guarda_a_ordem_e_ignora_musica_repetida_ao_acrescentar()
    {
        var playlists = new PlaylistRepository(_database, _songs);
        var id = playlists.Create(" Festa ", [_ids[2], _ids[0]]);
        Assert.True(playlists.AddSong(id, _ids[1]));
        Assert.False(playlists.AddSong(id, _ids[0]));
        Assert.Equal([_ids[2], _ids[0], _ids[1]], playlists.Find(id)!.Value.Songs.Select(s => s.Id));

        playlists.SetSongs(id, [_ids[1], _ids[2]]);
        Assert.Equal(("Festa", 2), (playlists.List().Single().Name, playlists.List().Single().Songs));

        Assert.Equal(2, _queue.AddMany([_ids[1], _ids[2]], "t", "T").Count);
        Assert.Equal([_ids[1], _ids[2]], _queue.Waiting().Select(i => i.Song.Id));
        Assert.True(playlists.Delete(id));
        Assert.Null(playlists.Find(id));
    }

    [Fact]
    public void Avisa_mudancas_so_quando_algo_muda()
    {
        var notices = 0;
        _queue.Changed += () => notices++;
        var a = Add(_ids[0]);
        _queue.Remove(a);
        _queue.Remove(a);
        _queue.Clear();
        Assert.Equal(2, notices);
    }

    public void Dispose() => _folder.Dispose();

    private long Add(long song, bool next = false) => _queue.Add(new QueueRequest(song, SingingMode.Solo, null, []), "tablet", "Tablet", next).Id;

    private QueueItem Sing(SingingMode mode, params long[] people) => _queue.Add(new QueueRequest(_ids[0], mode, null, [.. people.Select(p => new SingerRequest(p))]), "tablet", "Tablet");

    private IEnumerable<long> Order() => _queue.Waiting().Select(i => i.Id);
}
