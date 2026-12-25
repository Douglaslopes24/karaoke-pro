using KaraokePro.Core.Devices;

namespace KaraokePro.Server.Security;

/// <summary>Quem está fazendo a requisição.</summary>
public sealed record DeviceIdentity(string Id, string Name, DeviceRole Role, DeviceKind Kind, bool IsInternal)
{
    public static DeviceIdentity From(Device device) => new(device.Id, device.Name, device.Role, device.Kind, device.IsInternal);
}

/// <summary>
/// Regra de acesso de um endpoint. Todo endpoint precisa declarar a sua: sem regra, o
/// servidor recusa a requisição.
/// </summary>
public sealed record AccessRule(DeviceRole? Minimum, bool AllowDisplay)
{
    /// <summary>Aberto a qualquer aparelho da rede, mesmo sem parear.</summary>
    public static AccessRule Anonymous { get; } = new(null, true);

    public bool Permits(DeviceIdentity? device)
    {
        if (Minimum is null)
        {
            return true;
        }

        if (device is null)
        {
            return false;
        }

        return device.Role == DeviceRole.Display ? AllowDisplay : device.Role >= Minimum;
    }
}

public static class AccessRuleExtensions
{
    private const string ItemKey = "karaoke.device";

    public static TBuilder AllowUnpaired<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
        => builder.WithMetadata(AccessRule.Anonymous);

    /// <summary>Exige um papel mínimo. A televisão só passa quando <paramref name="allowDisplay"/> é verdadeiro.</summary>
    public static TBuilder RequireRole<TBuilder>(this TBuilder builder, DeviceRole minimum, bool allowDisplay = false)
        where TBuilder : IEndpointConventionBuilder
        => builder.WithMetadata(new AccessRule(minimum, allowDisplay));

    public static DeviceIdentity? FindDevice(this HttpContext context) => context.Items[ItemKey] as DeviceIdentity;

    public static DeviceIdentity RequireDevice(this HttpContext context)
        => context.FindDevice() ?? throw new InvalidOperationException("Endpoint sem aparelho identificado.");

    internal static void SetDevice(this HttpContext context, DeviceIdentity device) => context.Items[ItemKey] = device;
}
