using System.Text.Json;
using System.Text.Json.Nodes;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Microphones;
using KaraokePro.Core.Settings;
using KaraokePro.Server.Microphones;
using KaraokePro.Server.Security;
using Microsoft.AspNetCore.Mvc;

namespace KaraokePro.Server.Api;

public sealed record NewMicrophoneBody(string DeviceId, int? Channel, string? Name);

/// <summary>Os microfones do PC. Ligar e trocar dispositivos é do administrador; passar o som, de quem opera a festa.</summary>
internal static class MicrophoneApi
{
    private static readonly string[] Wiring = [nameof(MicrophoneProfile.DeviceId), nameof(MicrophoneProfile.Channel), nameof(MicrophoneProfile.Exclusive)];

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/microphones", (MicrophoneService microphones) => microphones.State()).RequireRole(DeviceRole.Guest, allowDisplay: true);

        app.MapPost("/api/microphones", (NewMicrophoneBody body, MicrophoneService microphones)
            => Guarded(() => microphones.Add(body.DeviceId, Math.Clamp(body.Channel ?? 0, 0, 63), body.Name))).RequireRole(DeviceRole.Admin);

        app.MapPatch("/api/microphones/{id}", (string id, [FromBody] JsonObject change, HttpContext context, MicrophoneService microphones)
            => context.RequireDevice().Role < DeviceRole.Admin && change.Any(field => Wiring.Contains(field.Key, StringComparer.OrdinalIgnoreCase))
                ? ApiErrors.Forbidden("Só um administrador troca o dispositivo de um microfone.")
                : Guarded(() => microphones.Change(id, change))).RequireRole(DeviceRole.Operator);

        app.MapDelete("/api/microphones/{id}", (string id, MicrophoneService microphones)
            => microphones.Remove(id) ? Results.NoContent() : Gone()).RequireRole(DeviceRole.Admin);

        app.MapPost("/api/microphones/{id}/calibration", async (string id, MicrophoneService microphones, HttpContext context) =>
        {
            try
            {
                return Results.Json(await microphones.CalibrateAsync(id, context.RequestAborted), SettingsStore.Json);
            }
            catch (MicrophoneException error)
            {
                return ApiErrors.Conflict(error.Message);
            }
        }).RequireRole(DeviceRole.Operator);
    }

    private static IResult Guarded(Func<object?> action)
    {
        try
        {
            return action() is { } result ? Results.Json(result, SettingsStore.Json) : Gone();
        }
        catch (MicrophoneException error)
        {
            return ApiErrors.Conflict(error.Message);
        }
        catch (JsonException)
        {
            return ApiErrors.Invalid("Um dos valores não é aceito.");
        }
    }

    private static IResult Gone() => ApiErrors.NotFound("Esse microfone não existe mais.");
}
