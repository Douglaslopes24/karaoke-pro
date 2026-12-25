using System.Net;
using System.Net.Http.Headers;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Library;
using KaraokePro.Tests;

namespace KaraokePro.Server.Tests;

public sealed class CatalogApiTests : IAsyncLifetime
{
    private TestServer _server = null!;
    private IReadOnlyList<long> _ids = [];

    public async Task InitializeAsync()
    {
        _server = await TestServer.StartAsync();
        _ids = Samples.Fill(_server.Get<SongRepository>());
    }

    public Task DisposeAsync() => _server.DisposeAsync().AsTask();

    [Fact]
    public async Task Fila_muda_em_todos_os_aparelhos_ao_mesmo_tempo()
    {
        using var tablet = await _server.PairAsync(name: "Tablet da sala");
        using var phone = await _server.PairAsync(DeviceRole.Guest, "Celular da Bia", DeviceKind.Phone);
        using var tv = await _server.PairAsync(DeviceRole.Display, "TV", DeviceKind.Tv);
        await using var onTablet = await tablet.ConnectAsync("queue");
        await using var onTv = await tv.ConnectAsync("queue");

        var bia = (await phone.PostAsync("/api/participants", new { name = "Bia" })).GetProperty("id").GetInt64();
        await phone.PostAsync("/api/queue", new { songId = _ids[0], singers = new[] { new { participantId = bia } } });

        foreach (var socket in new[] { onTablet, onTv })
        {
            var queue = await socket.StateAsync("queue", q => q.GetProperty("items").GetArrayLength() == 1);
            var item = queue.GetProperty("items")[0];
            Assert.Equal("Evidências", item.GetProperty("song").GetProperty("title").GetString());
            Assert.Equal("Bia", item.GetProperty("singers")[0].GetProperty("participant").GetProperty("name").GetString());
            Assert.Equal("Celular da Bia", item.GetProperty("addedByName").GetString());
            Assert.Equal("solo", item.GetProperty("mode").GetString());
        }
    }

    [Theory]
    [InlineData("media=video", new[] { "Águas de Março" })]
    [InlineData("media=Video", new[] { "Águas de Março" })]
    [InlineData("genre=Rock&sort=title", new[] { "99 Problemas" })]
    [InlineData("sort=artist&limit=2", new[] { "99 Problemas", "Evidências" })]
    public async Task Filtros_sao_escritos_como_no_resto_da_api(string query, string[] titles)
    {
        using var guest = await _server.PairAsync(DeviceRole.Guest);
        Assert.Equal(titles, (await guest.GetJsonAsync($"/api/songs?{query}")).GetProperty("items").EnumerateArray().Select(s => s.GetProperty("title").GetString()));
        await guest.SendAsync(HttpMethod.Get, "/api/songs?media=fita", expect: HttpStatusCode.BadRequest);
        await guest.SendAsync(HttpMethod.Get, "/api/songs?sort=77", expect: HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Convidado_so_mexe_no_que_pediu()
    {
        using var operatorTablet = await _server.PairAsync();
        using var guest = await _server.PairAsync(DeviceRole.Guest, "Convidado");
        var others = (await operatorTablet.PostAsync("/api/queue", new { songId = _ids[0] })).GetProperty("id").GetInt64();
        var mine = (await guest.PostAsync("/api/queue", new { songId = _ids[1] })).GetProperty("id").GetInt64();

        await guest.DeleteAsync($"/api/queue/{others}", HttpStatusCode.Forbidden);
        await guest.PutAsync($"/api/queue/{others}", new { songId = _ids[0] }, HttpStatusCode.Forbidden);
        await guest.PostAsync($"/api/queue/{mine}/move", new { beforeId = others }, HttpStatusCode.Forbidden);
        await guest.PostAsync("/api/queue", new { songId = _ids[2], next = true }, HttpStatusCode.Forbidden);
        await guest.DeleteAsync("/api/queue", HttpStatusCode.Forbidden);
        await guest.PostAsync("/api/playlists", new { name = "x" }, HttpStatusCode.Forbidden);
        await guest.DeleteAsync($"/api/queue/{mine}", HttpStatusCode.NoContent);

        await operatorTablet.PostAsync("/api/queue", new { songId = _ids[2], next = true });
        var titles = (await operatorTablet.GetJsonAsync("/api/queue")).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("song").GetProperty("title").GetString());
        Assert.Equal(["É o Amor", "Evidências"], titles);
    }

    [Fact]
    public async Task Pedido_impossivel_volta_com_explicacao()
    {
        using var tablet = await _server.PairAsync();
        var error = await tablet.PostAsync("/api/queue", new { songId = 9999 }, HttpStatusCode.Conflict);
        Assert.Equal("Essa música não está mais na biblioteca.", error.GetProperty("message").GetString());
        await tablet.PostAsync("/api/queue", new { songId = _ids[0], mode = "duet", singers = Array.Empty<object>() }, HttpStatusCode.Conflict);
        await tablet.PostAsync("/api/queue", new { songId = _ids[0], mode = "coral" }, HttpStatusCode.BadRequest);
        await tablet.DeleteAsync("/api/queue/777", HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Catalogo_responde_busca_artistas_generos_e_inicio()
    {
        using var phone = await _server.PairAsync(DeviceRole.Guest);
        var found = await phone.GetJsonAsync("/api/songs?q=agua%20marc&limit=5");
        Assert.Equal("Águas de Março", found.GetProperty("items")[0].GetProperty("title").GetString());
        Assert.Equal("video", found.GetProperty("items")[0].GetProperty("media").GetString());
        Assert.Equal(2, found.GetProperty("items")[0].GetProperty("parts").GetInt32());
        Assert.Equal(4, (await phone.GetJsonAsync("/api/artists")).GetProperty("total").GetInt32());
        Assert.Equal("Sertanejo", (await phone.GetJsonAsync("/api/genres"))[0].GetProperty("name").GetString());

        await phone.PutAsync($"/api/songs/{_ids[3]}/favorite", new { });
        var home = await phone.GetJsonAsync("/api/home");
        Assert.Equal("Garota de Ipanema", home.GetProperty("favorites")[0].GetProperty("title").GetString());
        Assert.Equal(6, home.GetProperty("added").GetArrayLength());
        Assert.Equal(1, (await phone.GetJsonAsync("/api/songs?scored=true&artist=" + found.GetProperty("items")[0].GetProperty("artistId"))).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Foto_do_participante_so_aceita_imagem_de_verdade()
    {
        using var guest = await _server.PairAsync(DeviceRole.Guest);
        using var other = await _server.PairAsync(DeviceRole.Guest, "Outro");
        var id = (await guest.PostAsync("/api/participants", new { name = "Bia" })).GetProperty("id").GetInt64();
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, .. new byte[64]];

        Assert.Equal(HttpStatusCode.Forbidden, await Upload(other, jpeg));
        Assert.Equal(HttpStatusCode.BadRequest, await Upload(guest, "<svg onload=alert(1)>"u8.ToArray()));
        Assert.Equal(HttpStatusCode.BadRequest, await Upload(guest, [0xFF, 0xD8, 0xFF, .. new byte[1024 * 1024]]));
        Assert.Equal(HttpStatusCode.OK, await Upload(guest, jpeg));

        var avatar = (await guest.GetJsonAsync("/api/participants"))[0].GetProperty("avatar").GetString();
        using var image = await guest.Http.GetAsync($"/media/avatars/{avatar}");
        Assert.Equal("image/jpeg", image.Content.Headers.ContentType?.MediaType);

        // Trocar apaga a foto anterior do disco.
        Assert.Equal(HttpStatusCode.OK, await Upload(guest, jpeg));
        Assert.Single(Directory.GetFiles(Path.Combine(_server.Folder, "avatares")));

        using var stranger = _server.Client();
        await stranger.SendAsync(HttpMethod.Get, $"/media/avatars/{avatar}", expect: HttpStatusCode.Unauthorized);
        await guest.SendAsync(HttpMethod.Get, "/media/avatars/..%2f..%2fkaraokepro.db", expect: HttpStatusCode.NotFound);

        async Task<HttpStatusCode> Upload(TestClient client, byte[] bytes)
        {
            using var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            using var response = await client.Http.PutAsync($"/api/participants/{id}/avatar", content);
            return response.StatusCode;
        }
    }

    [Fact]
    public async Task Participantes_convidado_edita_os_seus_e_operador_edita_todos()
    {
        using var guest = await _server.PairAsync(DeviceRole.Guest);
        using var tablet = await _server.PairAsync();
        var fromTablet = (await tablet.PostAsync("/api/participants", new { name = "Rui" })).GetProperty("id").GetInt64();
        var fromGuest = (await guest.PostAsync("/api/participants", new { name = "Bia" })).GetProperty("id").GetInt64();

        await guest.PutAsync($"/api/participants/{fromTablet}", new { name = "Outro" }, HttpStatusCode.Forbidden);
        await guest.DeleteAsync($"/api/participants/{fromTablet}", HttpStatusCode.Forbidden);
        await guest.PutAsync($"/api/participants/{fromGuest}", new { name = "Beatriz", color = 3 });
        await guest.PostAsync("/api/participants", new { name = "rui" }, HttpStatusCode.Conflict);
        await tablet.DeleteAsync($"/api/participants/{fromGuest}", HttpStatusCode.NoContent);
        Assert.Equal(1, (await guest.GetJsonAsync("/api/participants")).GetArrayLength());
    }

    [Fact]
    public async Task Fila_vira_lista_e_a_lista_volta_para_a_fila()
    {
        using var tablet = await _server.PairAsync();
        await tablet.PostAsync("/api/queue/save", new { name = "Vazia" }, HttpStatusCode.Conflict);
        await tablet.PostAsync("/api/queue", new { songId = _ids[0] });
        await tablet.PostAsync("/api/queue", new { songId = _ids[1] });
        var id = (await tablet.PostAsync("/api/queue/save", new { name = "Sexta" })).GetProperty("id").GetInt64();
        await tablet.DeleteAsync("/api/queue", HttpStatusCode.NoContent);

        await tablet.PostAsync($"/api/playlists/{id}/queue");
        Assert.Equal(2, (await tablet.GetJsonAsync("/api/queue")).GetProperty("items").GetArrayLength());
        Assert.Equal("Sexta", (await tablet.GetJsonAsync("/api/playlists"))[0].GetProperty("name").GetString());
    }
}
