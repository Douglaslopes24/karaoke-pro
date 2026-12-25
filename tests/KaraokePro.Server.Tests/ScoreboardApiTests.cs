using System.Net;
using System.Text.Json;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Library;
using KaraokePro.Core.Performances;
using KaraokePro.Tests;

namespace KaraokePro.Server.Tests;

/// <summary>Ranking, fichas, correções do histórico e competições, como os aparelhos veem.</summary>
public sealed class ScoreboardApiTests : IAsyncLifetime
{
    private TestServer _server = null!;
    private TestClient _tablet = null!;
    private TestClient _guest = null!;
    private IReadOnlyList<long> _songs = [];
    private long _ana;
    private long _bia;

    public async Task InitializeAsync()
    {
        _server = await TestServer.StartAsync();
        _songs = Samples.Fill(_server.Get<SongRepository>());
        _tablet = await _server.PairAsync();
        _guest = await _server.PairAsync(DeviceRole.Guest, "Convidado", DeviceKind.Phone);
        _ana = await AddPersonAsync("Ana");
        _bia = await AddPersonAsync("Bia");
    }

    public Task DisposeAsync()
    {
        _tablet.Dispose();
        _guest.Dispose();
        return _server.DisposeAsync().AsTask();
    }

    [Fact]
    public async Task Ranking_ficha_e_marcas_da_musica_contam_as_mesmas_notas()
    {
        using var tv = await _server.PairAsync(DeviceRole.Display, "TV", DeviceKind.Tv);
        await using var screen = await tv.ConnectAsync("scoreboard");
        var version = (await screen.StateAsync("scoreboard")).GetProperty("version").GetInt64();
        Add(Samples.Sung(_songs[0], (_ana, 91.5)));
        Add(Samples.Sung(_songs[0], (_bia, 94), (_ana, 80)));
        await screen.StateAsync("scoreboard", s => s.GetProperty("version").GetInt64() == version + 2);

        var tonight = await tv.GetJsonAsync("/api/ranking");
        Assert.Equal([("Bia", 94), ("Ana", 91.5)], Singers(tonight).Select(s => (Name(s), s.GetProperty("best").GetDouble())));
        Assert.True(tonight.GetProperty("since").GetDateTimeOffset() > DateTimeOffset.UtcNow.AddDays(-1.1));
        var duels = await _guest.GetJsonAsync("/api/ranking?period=all&by=duels");
        Assert.Equal([("Bia", 1), ("Ana", 0)], Singers(duels).Select(s => (Name(s), s.GetProperty("wins").GetInt32())));
        Assert.Equal(JsonValueKind.Null, duels.GetProperty("since").ValueKind);
        await _guest.SendAsync(HttpMethod.Get, "/api/ranking?period=semana", expect: HttpStatusCode.BadRequest);

        var marks = (await _guest.GetJsonAsync($"/api/songs/{_songs[0]}")).GetProperty("marks");
        Assert.Equal([("Bia", 94), ("Ana", 91.5)], marks.EnumerateArray().Select(m => (Name(m), m.GetProperty("total").GetDouble())));

        var profile = await _guest.GetJsonAsync($"/api/participants/{_ana}/profile");
        Assert.Equal((2, 2, 2), (profile.GetProperty("performances").GetInt32(), profile.GetProperty("ranking").GetProperty("position").GetInt32(), profile.GetProperty("ranked").GetInt32()));
        Assert.Equal([91.5, 80], profile.GetProperty("recent").EnumerateArray().Select(r => r.GetProperty("total").GetDouble()));
        Assert.False(Assert.Single(profile.GetProperty("marks").EnumerateArray()).GetProperty("isRecord").GetBoolean());
        await _guest.SendAsync(HttpMethod.Get, "/api/participants/999/profile", expect: HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Operador_corrige_quem_cantou_e_apaga_o_que_nao_valeu()
    {
        var id = Add(Samples.Sung(_songs[0], (_ana, 90))).Id;
        await _guest.PutAsync($"/api/performances/{id}/singers", new { participants = new[] { _bia } }, HttpStatusCode.Forbidden);
        await _guest.DeleteAsync($"/api/performances/{id}", HttpStatusCode.Forbidden);

        var corrected = await _tablet.PutAsync($"/api/performances/{id}/singers", new { participants = new[] { _bia } });
        Assert.Equal("Bia", Name(corrected.GetProperty("singers")[0]));
        Assert.Equal(["Bia"], Singers(await _guest.GetJsonAsync("/api/ranking")).Select(Name));

        var refusal = await _tablet.PutAsync($"/api/performances/{id}/singers", new { participants = new[] { _bia, _ana } }, HttpStatusCode.Conflict);
        Assert.NotEmpty(refusal.GetProperty("message").GetString()!);
        await _tablet.PutAsync("/api/performances/999/singers", new { participants = new[] { _bia } }, HttpStatusCode.NotFound);

        await _tablet.DeleteAsync($"/api/performances/{id}", HttpStatusCode.NoContent);
        await _tablet.DeleteAsync($"/api/performances/{id}", HttpStatusCode.NotFound);
        Assert.Empty(Singers(await _guest.GetJsonAsync("/api/ranking")));
    }

    [Fact]
    public async Task Competicao_criada_num_tablet_vale_na_fila_e_todos_acompanham()
    {
        await using var phone = await _guest.ConnectAsync("scoreboard", "queue");
        object cup = new { name = "  Noite   de sexta ", kind = "league", songsEach = 1, participants = new[] { _ana, _bia } };
        await _guest.PostAsync("/api/competitions", cup, HttpStatusCode.Forbidden);
        var id = (await _tablet.PostAsync("/api/competitions", cup)).GetProperty("id").GetInt64();
        await phone.StateAsync("scoreboard", s => s.GetProperty("competitions") is var all && all.GetArrayLength() == 1 && all[0].GetProperty("name").GetString() == "Noite de sexta");

        // Quem chega depois entra; quem não vai cantar sai.
        var rui = await AddPersonAsync("Rui");
        await _guest.PostAsync("/api/queue", Request(rui), HttpStatusCode.Conflict);
        Assert.Equal(3, (await _tablet.PostAsync($"/api/competitions/{id}/entries", new { participantId = rui })).GetProperty("standings").GetArrayLength());
        var queued = (await _guest.PostAsync("/api/queue", Request(rui))).GetProperty("id").GetInt64();
        await phone.StateAsync("queue", s => s.GetProperty("items").GetArrayLength() == 1 && s.GetProperty("items")[0].GetProperty("competition").GetProperty("id").GetInt64() == id);
        await _guest.DeleteAsync($"/api/queue/{queued}");
        Assert.Equal(2, (await _tablet.DeleteAsync($"/api/competitions/{id}/entries/{rui}")).GetProperty("standings").GetArrayLength());

        Add(Samples.Sung(_songs[0], (_ana, 90)) with { CompetitionId = id });
        await _guest.PostAsync("/api/queue", Request(_ana), HttpStatusCode.Conflict);
        var waiting = (await _guest.PostAsync("/api/queue", Request(_bia))).GetProperty("id").GetInt64();
        var ended = await _tablet.PatchAsync($"/api/competitions/{id}", new { name = "Final", ended = true });
        Assert.Equal(("Final", "Ana"), (ended.GetProperty("name").GetString(), Assert.Single(ended.GetProperty("champions").EnumerateArray()).GetProperty("name").GetString()));

        // Encerrada, ela deixa de valer para o que ainda está na fila, e quem pediu continua na fila.
        var queue = await phone.StateAsync("queue", s => s.GetProperty("items").GetArrayLength() == 1 && s.GetProperty("items")[0].GetProperty("competition").ValueKind == JsonValueKind.Null);
        Assert.Equal(waiting, queue.GetProperty("items")[0].GetProperty("id").GetInt64());

        Assert.Equal(JsonValueKind.Null, (await _tablet.PatchAsync($"/api/competitions/{id}", new { ended = false })).GetProperty("endedAt").ValueKind);
        Assert.Equal(1, (await _guest.GetJsonAsync("/api/competitions")).GetProperty("total").GetInt32());
        await _tablet.DeleteAsync($"/api/competitions/{id}", HttpStatusCode.NoContent);
        await _guest.SendAsync(HttpMethod.Get, $"/api/competitions/{id}", expect: HttpStatusCode.NotFound);
        await phone.StateAsync("scoreboard", s => s.GetProperty("competitions").GetArrayLength() == 0);

        object Request(long person) => new { songId = _songs[0], singers = new[] { new { participantId = person } }, competitionId = id };
    }

    [Fact]
    public async Task Confronto_e_decidido_e_desfeito_pelo_operador()
    {
        var cup = await _tablet.PostAsync("/api/competitions", new { name = "Copa", kind = "knockout", participants = new[] { _ana, _bia } });
        var match = $"/api/competitions/{cup.GetProperty("id").GetInt64()}/matches/0/0";
        await _guest.PutAsync(match, new { winnerId = _bia }, HttpStatusCode.Forbidden);
        Assert.Equal("Bia", Assert.Single((await _tablet.PutAsync(match, new { winnerId = _bia })).GetProperty("champions").EnumerateArray()).GetProperty("name").GetString());
        var undone = await _tablet.PutAsync(match, new { winnerId = (long?)null });
        Assert.Equal((JsonValueKind.Null, 0), (undone.GetProperty("endedAt").ValueKind, undone.GetProperty("champions").GetArrayLength()));
        await _tablet.PutAsync(match, new { winnerId = 999 }, HttpStatusCode.Conflict);
        await _tablet.PutAsync(match.Replace("0/0", "3/7", StringComparison.Ordinal), new { winnerId = _bia }, HttpStatusCode.Conflict);
    }

    private async Task<long> AddPersonAsync(string name) => (await _tablet.PostAsync("/api/participants", new { name })).GetProperty("id").GetInt64();

    private Performance Add(PerformanceDraft draft) => _server.Get<PerformanceRepository>().Add(draft);

    private static IEnumerable<JsonElement> Singers(JsonElement ranking) => ranking.GetProperty("singers").EnumerateArray();

    private static string Name(JsonElement row) => row.GetProperty("participant").GetProperty("name").GetString()!;
}
