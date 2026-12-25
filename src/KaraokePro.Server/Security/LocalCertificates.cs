using System.Formats.Asn1;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using KaraokePro.Server.Discovery;

namespace KaraokePro.Server.Security;

/// <summary>
/// Certificado próprio para o endereço seguro (https). O Android só instala o app na tela
/// inicial quando o endereço é seguro, e não existe autoridade pública que emita certificado
/// para "karaoke.local". A raiz gerada aqui é única deste PC e só vale para nomes .local e
/// endereços de rede doméstica: mesmo que a chave vazasse, não serviria para sites da internet.
/// </summary>
public sealed class LocalCertificates : IDisposable
{
    private const int RootYears = 10;
    private const int ServerDays = 390;
    private static readonly TimeSpan RenewBefore = TimeSpan.FromDays(30);

    private readonly string _folder;
    private readonly ServerAddresses _addresses;
    private readonly TimeProvider _time;
    private readonly ILogger<LocalCertificates> _log;
    private readonly Lock _lock = new();
    private X509Certificate2? _root;
    private X509Certificate2? _server;
    private string _serverNames = "";

    public LocalCertificates(string folder, ServerAddresses addresses, TimeProvider time, ILogger<LocalCertificates> log)
    {
        _folder = folder;
        _addresses = addresses;
        _time = time;
        _log = log;
    }

    /// <summary>Certificado da raiz, sem a chave, para instalar no aparelho.</summary>
    public byte[] RootCertificateDer()
    {
        lock (_lock)
        {
            return Root().Export(X509ContentType.Cert);
        }
    }

    public string RootFingerprint()
    {
        lock (_lock)
        {
            return string.Join(':', Root().GetCertHash(HashAlgorithmName.SHA256).Take(8).Select(b => b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)));
        }
    }

    /// <summary>Certificado do servidor, reemitido quando os endereços mudam ou o prazo está acabando.</summary>
    public X509Certificate2 Current()
    {
        lock (_lock)
        {
            var names = NameList();
            if (_server is null || _serverNames != names || _server.NotAfter.ToUniversalTime() - _time.GetUtcNow().UtcDateTime < RenewBefore)
            {
                _server = Issue(Root());
                _serverNames = names;
                _log.LogInformation("Certificado local emitido para {Names}", names);
            }

            return _server;
        }
    }

    public void Dispose()
    {
        _root?.Dispose();
        _server?.Dispose();
    }

    private string NameList() => string.Join(", ", new[] { _addresses.LocalName }.Concat(_addresses.Lan.Select(a => a.Address.ToString())));

    private X509Certificate2 Root()
    {
        if (_root is not null)
        {
            return _root;
        }

        var file = Path.Combine(_folder, "raiz.pfx");
        if (File.Exists(file))
        {
            try
            {
                var stored = X509CertificateLoader.LoadPkcs12FromFile(file, null, X509KeyStorageFlags.Exportable);
                if (stored.NotAfter.ToUniversalTime() > _time.GetUtcNow().UtcDateTime.AddDays(ServerDays))
                {
                    return _root = stored;
                }
            }
            catch (CryptographicException error)
            {
                _log.LogWarning(error, "O certificado local estava ilegível e será recriado; será preciso instalá-lo de novo nos aparelhos");
            }
        }

        Directory.CreateDirectory(_folder);
        _root = CreateRoot();
        File.WriteAllBytes(file, _root.Export(X509ContentType.Pkcs12));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        return _root;
    }

    private X509Certificate2 CreateRoot()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN=Karaokê Pro ({Environment.MachineName}), O=Karaokê Pro", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        request.CertificateExtensions.Add(OnlyLocalNames());
        var now = _time.GetUtcNow();
        using var certificate = request.CreateSelfSigned(now.AddDays(-1), now.AddYears(RootYears));
        return Reload(certificate);
    }

    private X509Certificate2 Issue(X509Certificate2 root)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={_addresses.LocalName}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(root, true, false));

        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(_addresses.LocalName);
        if (_addresses.LocalName != $"{_addresses.HostLabel}.local")
        {
            names.AddDnsName($"{_addresses.HostLabel}.local");
        }

        names.AddDnsName("localhost");
        names.AddIpAddress(IPAddress.Loopback);
        foreach (var lan in _addresses.Lan.Where(a => IsPrivate(a.Address)))
        {
            names.AddIpAddress(lan.Address);
        }

        request.CertificateExtensions.Add(names.Build());
        var now = _time.GetUtcNow();
        using var signed = request.Create(root, now.AddDays(-1), now.AddDays(ServerDays), RandomNumberGenerator.GetBytes(16));
        using var withKey = signed.CopyWithPrivateKey(key);
        return Reload(withKey);
    }

    /// <summary>O Windows não aceita chave só em memória no TLS; exportar e reler resolve.</summary>
    private static X509Certificate2 Reload(X509Certificate2 certificate)
        => X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pkcs12), null, X509KeyStorageFlags.Exportable);

    private static bool IsPrivate(IPAddress address) => address.GetAddressBytes() switch
    {
        [10, ..] or [192, 168, ..] or [169, 254, ..] or [127, ..] => true,
        [172, var second, ..] => second is >= 16 and < 32,
        _ => false,
    };

    /// <summary>Restrição de nomes (RFC 5280, 4.2.1.10): .local, localhost e faixas privadas.</summary>
    private static X509Extension OnlyLocalNames()
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0)))
        {
            foreach (var name in new[] { "local", "localhost" })
            {
                using (writer.PushSequence())
                {
                    writer.WriteCharacterString(UniversalTagNumber.IA5String, name, new Asn1Tag(TagClass.ContextSpecific, 2));
                }
            }

            byte[][] ranges =
            [
                [10, 0, 0, 0, 255, 0, 0, 0],
                [172, 16, 0, 0, 255, 240, 0, 0],
                [192, 168, 0, 0, 255, 255, 0, 0],
                [169, 254, 0, 0, 255, 255, 0, 0],
                [127, 0, 0, 0, 255, 0, 0, 0],
            ];
            foreach (var range in ranges)
            {
                using (writer.PushSequence())
                {
                    writer.WriteOctetString(range, new Asn1Tag(TagClass.ContextSpecific, 7));
                }
            }
        }

        return new X509Extension("2.5.29.30", writer.Encode(), critical: true);
    }
}
