using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using KaraokePro.Core.Data;
using KaraokePro.Core.Settings;
using KaraokePro.Server.Discovery;
using KaraokePro.Server.Security;
using Microsoft.Extensions.Logging.Abstractions;

namespace KaraokePro.Server.Tests;

public sealed class NetworkTests
{
    private static readonly IPAddress Lan = IPAddress.Parse("192.168.0.10");

    [Theory]
    [InlineData("192.168.0.10", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("[::1]", true)]
    [InlineData("localhost", true)]
    [InlineData("karaoke.local", true)]
    [InlineData("KARAOKE.LOCAL.", true)]
    [InlineData("karaoke.local.evil.com", false)]
    [InlineData("evil.com", false)]
    [InlineData("", false)]
    public void So_atende_por_nomes_do_proprio_pc(string host, bool expected)
    {
        using var addresses = new ServerAddresses();
        Assert.Equal(expected, addresses.IsOwnHost(host));
    }

    [Fact]
    public void Se_o_windows_nao_sabe_dizer_os_enderecos_o_programa_abre_e_nao_esquece_os_que_tinha()
    {
        var isBroken = true;
        using var addresses = new ServerAddresses("karaoke", null, () => isBroken ? throw new NetworkInformationException(50) : NetworkInterface.GetAllNetworkInterfaces()) { HttpPort = 8080 };
        Assert.Empty(addresses.Lan);
        Assert.Equal("http://localhost:8080", addresses.PrimaryUrl);

        isBroken = false;
        addresses.Refresh();
        using var healthy = new ServerAddresses();
        Assert.Equal(healthy.Lan, addresses.Lan);

        // Os aparelhos já usam este endereço: uma leitura que falha no meio da festa não o tira da tela.
        isBroken = true;
        addresses.Refresh();
        Assert.Equal(healthy.Lan, addresses.Lan);
    }

    [Fact]
    public async Task Sem_endereco_nenhum_olha_de_novo_de_tempos_em_tempos()
    {
        var readings = 0;
        using var addresses = new ServerAddresses("karaoke", null, () =>
        {
            Interlocked.Increment(ref readings);
            throw new NetworkInformationException(50);
        });
        using var setup = new MdnsSetup(addresses);
        await setup.Responder.StartAsync(CancellationToken.None);
        var watch = Stopwatch.StartNew();
        while (Volatile.Read(ref readings) < 4)
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"Só olhou {readings} vezes.");
            await Task.Delay(5);
        }

        await setup.Responder.StopAsync(CancellationToken.None);
    }

    [Fact]
    public void Responde_pelo_nome_com_o_endereco_e_avisa_que_nao_ha_ipv6()
    {
        using var setup = new MdnsSetup();
        var response = Ask(setup.Responder, "karaoke.local", DnsType.A);
        Assert.Equal(Lan.GetAddressBytes(), Assert.Single(response!.Answers).Data);
        Assert.Contains(response.Additionals, r => r.Type == DnsType.Nsec);

        Assert.Equal(DnsType.Nsec, Assert.Single(Ask(setup.Responder, "karaoke.local", DnsType.Aaaa)!.Answers).Type);
        Assert.Null(Ask(setup.Responder, "impressora.local", DnsType.A));
    }

    [Fact]
    public void Publica_o_servico_com_porta_e_texto()
    {
        using var setup = new MdnsSetup();
        var response = Ask(setup.Responder, MdnsResponder.ServiceType, DnsType.Ptr)!;
        Assert.Equal(DnsType.Ptr, Assert.Single(response.Answers).Type);
        var service = response.Additionals.Single(r => r.Type == DnsType.Srv);
        Assert.Equal(8080, (service.Data[4] << 8) | service.Data[5]);
    }

    [Fact]
    public void Mensagem_dns_sobrevive_a_ida_e_volta()
    {
        var original = new DnsMessage
        {
            Id = 77,
            IsResponse = true,
            Questions = { new DnsQuestion("karaoke.local", DnsType.A, true) },
            Answers = { DnsRecord.Address("karaoke.local", Lan, 120), DnsRecord.Pointer("_http._tcp.local", "Karaokê da Sala\\. 2._http._tcp.local", 10) },
        };
        var parsed = DnsMessage.TryParse(original.ToBytes())!;
        Assert.Equal(77, parsed.Id);
        Assert.True(parsed.Questions[0].UnicastResponse);
        Assert.Equal(original.Answers.Select(a => (a.Name, a.Type, a.Ttl, a.CacheFlush)), parsed.Answers.Select(a => (a.Name, a.Type, a.Ttl, a.CacheFlush)));
    }

    [Fact]
    public void Pacotes_malformados_sao_descartados_sem_erro()
    {
        // Nome que aponta para si mesmo: sem proteção, seria um laço infinito.
        byte[] loop = [0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0xC0, 12, 0, 1, 0, 1];
        Assert.Null(DnsMessage.TryParse(loop));

        var valid = new DnsMessage { Questions = { new DnsQuestion("karaoke.local", DnsType.A, false) }, Answers = { DnsRecord.Address("a.local", Lan, 1) } }.ToBytes();
        var random = new Random(1234);
        for (var i = 0; i < 20_000; i++)
        {
            var packet = valid.ToArray();
            for (var change = 0; change < random.Next(1, 6); change++)
            {
                packet[random.Next(packet.Length)] = (byte)random.Next(256);
            }

            _ = DnsMessage.TryParse(packet.AsSpan(0, random.Next(packet.Length + 1)));
        }
    }

    [Fact]
    public async Task Endereco_seguro_funciona_com_a_raiz_instalada_e_so_com_ela()
    {
        await using var server = await TestServer.StartAsync(options: o => o with { EnableHttps = true, HttpsPort = 0 });
        using var http = server.Client();
        var root = X509CertificateLoader.LoadCertificate(await http.Http.GetByteArrayAsync("/api/certificate"));
        Assert.False(root.HasPrivateKey);

        using var trusting = Https(root);
        Assert.Equal("ok", await trusting.GetStringAsync($"https://localhost:{server.Server.Addresses.HttpsPort}/healthz"));

        using var stranger = Https(null);
        await Assert.ThrowsAsync<HttpRequestException>(() => stranger.GetStringAsync($"https://localhost:{server.Server.Addresses.HttpsPort}/healthz"));
    }

    [Fact]
    public void Raiz_local_nao_serve_para_sites_da_internet()
    {
        var folder = Directory.CreateTempSubdirectory("karaokepro-ca-").FullName;
        using var addresses = new ServerAddresses("banco.com.br");
        using var certificates = new LocalCertificates(folder, addresses, TimeProvider.System, NullLogger<LocalCertificates>.Instance);
        // "banco.com.br.local" ainda é .local; a restrição está gravada na raiz e é crítica.
        var root = X509CertificateLoader.LoadCertificate(certificates.RootCertificateDer());
        var constraint = root.Extensions["2.5.29.30"];
        Assert.NotNull(constraint);
        Assert.True(constraint.Critical);
        Directory.Delete(folder, recursive: true);
    }

    private static HttpClient Https(X509Certificate2? root)
    {
        var handler = new SocketsHttpHandler { UseProxy = false };
        if (root is not null)
        {
            handler.SslOptions = new SslClientAuthenticationOptions
            {
                CertificateChainPolicy = new X509ChainPolicy
                {
                    TrustMode = X509ChainTrustMode.CustomRootTrust,
                    CustomTrustStore = { root },
                    RevocationMode = X509RevocationMode.NoCheck,
                },
            };
        }

        return new HttpClient(handler);
    }

    private static DnsMessage? Ask(MdnsResponder responder, string name, DnsType type)
        => responder.BuildResponse(new DnsMessage { Questions = { new DnsQuestion(name, type, false) } }, Lan, isLegacy: false);

    private sealed class MdnsSetup : IDisposable
    {
        private readonly string _folder = Directory.CreateTempSubdirectory("karaokepro-mdns-").FullName;
        private readonly ServerAddresses _addresses;
        private readonly Database _database;

        public MdnsSetup(ServerAddresses? addresses = null)
        {
            _addresses = addresses ?? new ServerAddresses { HttpPort = 8080 };
            _database = new Database(Path.Combine(_folder, "t.db"));
            _database.Migrate();
            Responder = new MdnsResponder(_addresses, new SettingsStore(_database), NullLogger<MdnsResponder>.Instance) { Patience = TimeSpan.FromMilliseconds(20) };
        }

        public MdnsResponder Responder { get; }

        public void Dispose()
        {
            Responder.Dispose();
            _addresses.Dispose();
            _database.Dispose();
            Directory.Delete(_folder, recursive: true);
        }
    }
}
