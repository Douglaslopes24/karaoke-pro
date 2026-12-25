using KaraokePro.Core.Devices;

namespace KaraokePro.Core.Settings;

public sealed record ServerSettings : ISettingsSection<ServerSettings>
{
    public static string SectionName => "server";

    /// <summary>Nome mostrado nos aparelhos: "Karaokê da Sala".</summary>
    public string Name { get; init; } = "Karaokê Pro";

    /// <summary>Porta preferida. Se estiver ocupada, o servidor escolhe outra e avisa no painel.</summary>
    public int HttpPort { get; init; } = 80;

    public int HttpsPort { get; init; } = 443;

    /// <summary>Endereço seguro com certificado próprio, necessário para instalar o app no Android.</summary>
    public bool HttpsEnabled { get; init; } = true;

    /// <summary>Papel de quem entra pelo QR Code ou pelo PIN.</summary>
    public DeviceRole DefaultRole { get; init; } = DeviceRole.Operator;

    public bool PinEnabled { get; init; } = true;

    /// <summary>Mostrar o QR Code e o PIN na televisão quando ninguém está cantando.</summary>
    public bool ShowPairingOnTv { get; init; } = true;

    public string Pin { get; init; } = "";

    public ServerSettings Normalize() => this with
    {
        Name = string.IsNullOrWhiteSpace(Name) ? "Karaokê Pro" : Name.Trim()[..Math.Min(Name.Trim().Length, 40)],
        HttpPort = HttpPort is > 0 and < 65536 ? HttpPort : 80,
        HttpsPort = HttpsPort is > 0 and < 65536 ? HttpsPort : 443,
        // Quem entra sozinho nunca vira administrador nem televisão.
        DefaultRole = DefaultRole is DeviceRole.Guest ? DeviceRole.Guest : DeviceRole.Operator,
    };
}
