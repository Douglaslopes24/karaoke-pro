using System.Reflection;
using KaraokePro.Core.Settings;

namespace KaraokePro.Server;

/// <summary>Identificador permanente deste servidor: diferencia dois karaokês na mesma rede.</summary>
public sealed class ServerIdentity(SettingsStore settings)
{
    public string Id { get; } = settings.Update<IdentitySettings>(s => s.Id.Length > 0 ? s : s with { Id = Guid.NewGuid().ToString("N") }).Id;

    public string Version { get; } = typeof(ServerIdentity).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0";

    private sealed record IdentitySettings : ISettingsSection<IdentitySettings>
    {
        public static string SectionName => "identity";

        public string Id { get; init; } = "";

        public IdentitySettings Normalize() => this;
    }
}
