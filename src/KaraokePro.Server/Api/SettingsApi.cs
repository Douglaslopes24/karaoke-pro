using System.Text.Json;
using System.Text.Json.Nodes;
using KaraokePro.Audio.Devices;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Settings;
using KaraokePro.Scoring;
using KaraokePro.Server.Security;
using Microsoft.AspNetCore.Mvc;

namespace KaraokePro.Server.Api;

/// <summary>
/// Configurações, uma rota por seção. A mudança traz só os campos mexidos: dois tablets, ou dois
/// controles arrastados em seguida, não desfazem o ajuste um do outro.
/// </summary>
internal static class SettingsApi
{
    public static void Map(IEndpointRouteBuilder app)
    {
        // O PIN tem rota própria, que sorteia um novo e avisa os aparelhos.
        Section<ServerSettings>(app, DeviceRole.Admin, except: nameof(ServerSettings.Pin));
        Section<DesktopSettings>(app, DeviceRole.Admin);
        Section<ScreenSettings>(app, DeviceRole.Admin);
        Section<SetupSettings>(app, DeviceRole.Admin);
        Section<StageSettings>(app, DeviceRole.Operator);
        Section<ScoringSettings>(app, DeviceRole.Operator);
        Section<MixSettings>(app, DeviceRole.Operator);
        Section<SoundSettings>(app, DeviceRole.Admin, complete: (sound, services) => sound with
        {
            // O nome fica guardado para dizer qual saída falta quando ela não estiver ligada.
            OutputName = services.GetRequiredService<IAudioBackend>().Devices(AudioDirection.Output).FirstOrDefault(d => d.Id == sound.OutputDevice)?.Name ?? sound.OutputName,
        });
    }

    private static void Section<T>(IEndpointRouteBuilder app, DeviceRole role, Func<T, IServiceProvider, T>? complete = null, string? except = null)
        where T : class, ISettingsSection<T>, new()
    {
        var path = $"/api/settings/{T.SectionName}";
        var hidden = except is null ? "" : JsonNamingPolicy.CamelCase.ConvertName(except);

        app.MapGet(path, (SettingsStore settings) => View(settings.Get<T>())).RequireRole(role);
        app.MapPatch(path, ([FromBody] JsonObject change, SettingsStore settings, IServiceProvider services) =>
        {
            change.Remove(hidden);
            try
            {
                return Results.Json(View(settings.Merge<T>(change, complete is null ? null : merged => complete(merged, services))), SettingsStore.Json);
            }
            catch (JsonException)
            {
                return ApiErrors.Invalid("Um dos valores não é aceito.");
            }
        }).RequireRole(role);

        JsonObject View(T section)
        {
            var view = JsonSerializer.SerializeToNode(section, SettingsStore.Json)!.AsObject();
            view.Remove(hidden);
            return view;
        }
    }
}
