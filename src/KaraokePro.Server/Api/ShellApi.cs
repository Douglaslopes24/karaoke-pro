using KaraokePro.Core.Devices;
using KaraokePro.Core.Settings;
using KaraokePro.Server.Security;
using KaraokePro.Server.Shell;

namespace KaraokePro.Server.Api;

public sealed record ShellSwitch(bool Enabled);

/// <summary>Janela da televisão e início automático, comandados pelo painel.</summary>
internal static class ShellApi
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/settings/desktop", (SettingsStore settings) => settings.Get<DesktopSettings>()).RequireRole(DeviceRole.Admin);

        app.MapPut("/api/settings/desktop", (DesktopSettings body, SettingsStore settings) => settings.Update<DesktopSettings>(_ => body)).RequireRole(DeviceRole.Admin);

        app.MapPost("/api/shell/tv", (ShellSwitch body, IDesktopShell shell) => Run(shell, () => shell.SetTvOpen(body.Enabled))).RequireRole(DeviceRole.Admin);

        app.MapPost("/api/shell/startup", (ShellSwitch body, IDesktopShell shell) => Run(shell, () => shell.SetStartWithWindows(body.Enabled))).RequireRole(DeviceRole.Admin);
    }

    private static IResult Run(IDesktopShell shell, Action action)
    {
        if (!shell.State.Available)
        {
            return ApiErrors.Conflict("O servidor está rodando sem janelas neste computador.");
        }

        action();
        return Results.NoContent();
    }
}
