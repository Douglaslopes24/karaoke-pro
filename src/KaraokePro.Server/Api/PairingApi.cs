using KaraokePro.Core.Devices;
using KaraokePro.Core.Settings;
using KaraokePro.Server.Discovery;
using KaraokePro.Server.Realtime;
using KaraokePro.Server.Security;

namespace KaraokePro.Server.Api;

public sealed record PairBody(string? Pin, string? Ticket, string? Name, DeviceKind? Kind, string? Platform);

public sealed record RenameBody(string Name);

public sealed record DeviceBody(string Name, DeviceRole Role);

public sealed record SessionView(bool Paired, SessionDevice? Device, string ServerName, bool PinEnabled);

public sealed record SessionDevice(string Id, string Name, DeviceRole Role, DeviceKind Kind);

internal static class PairingApi
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/info", (HttpContext context, SettingsStore settings, ServerIdentity identity) =>
        {
            // Lido também a partir do endereço por IP, para descobrir se este aparelho alcança
            // "karaoke.local". Não expõe nada além do nome.
            context.Response.Headers.AccessControlAllowOrigin = "*";
            context.Response.Headers["Cross-Origin-Resource-Policy"] = "cross-origin";
            context.Response.Headers.CacheControl = "no-store";
            var server = settings.Get<ServerSettings>();
            return new { app = "karaoke-pro", id = identity.Id, name = server.Name, version = identity.Version };
        }).AllowUnpaired();

        app.MapGet("/api/session", (HttpContext context, SettingsStore settings) => View(context.FindDevice(), settings)).AllowUnpaired();

        app.MapPost("/api/session", (PairBody body, HttpContext context, PairingService pairing, SettingsStore settings) =>
        {
            var isTv = RequestGuard.IsTvRequest(context.Request);
            var request = new PairingRequest(
                body.Name ?? "",
                isTv ? DeviceKind.Tv : body.Kind is DeviceKind.Tablet or DeviceKind.Phone or DeviceKind.Computer ? body.Kind.Value : DeviceKind.Tablet,
                Clean(body.Platform),
                context.Connection.RemoteIpAddress);

            var outcome = body switch
            {
                { Ticket.Length: > 0 } => pairing.PairWithTicket(body.Ticket, request),
                { Pin.Length: > 0 } => pairing.PairWithPin(body.Pin, request),
                _ => new PairingOutcome(null, null, PairingFailure.WrongPin),
            };

            if (outcome.Device is null)
            {
                return Refuse(outcome);
            }

            RequestGuard.WriteCookie(context, outcome.Token!);
            return Results.Json(View(DeviceIdentity.From(outcome.Device), settings), SettingsStore.Json);
        }).AllowUnpaired();

        app.MapPatch("/api/session", (RenameBody body, HttpContext context, DeviceDirectory devices, SettingsStore settings) =>
        {
            var device = context.RequireDevice();
            var updated = devices.Update(device.Id, body.Name, device.Role);
            return updated is null ? ApiErrors.NotFound("Aparelho não encontrado.") : Results.Json(View(DeviceIdentity.From(updated), settings), SettingsStore.Json);
        }).RequireRole(DeviceRole.Guest);

        app.MapDelete("/api/session", (HttpContext context, DeviceDirectory devices) =>
        {
            devices.Remove(context.RequireDevice().Id);
            context.Response.Cookies.Delete(RequestGuard.IsTvRequest(context.Request) ? RequestGuard.TvCookieName : RequestGuard.CookieName);
            return Results.NoContent();
        }).RequireRole(DeviceRole.Guest);

        app.MapPost("/api/session/handoff", (HttpContext context, PairingService pairing, ServerAddresses addresses) =>
        {
            var ticket = pairing.CreateHandoffTicket(context.Request.Cookies[RequestGuard.CookieName]!);
            return new
            {
                url = $"{addresses.UrlFor(addresses.LocalName)}/?t={ticket}",
                secureUrl = addresses.HttpsPort is null ? null : $"{addresses.UrlFor(addresses.LocalName, https: true)}/?t={ticket}",
            };
        }).RequireRole(DeviceRole.Guest);

        app.MapGet("/api/devices", (ServerTopics topics) => topics.Devices()).RequireRole(DeviceRole.Admin);

        app.MapPut("/api/devices/{id}", (string id, DeviceBody body, DeviceDirectory devices) =>
        {
            var device = devices.Find(id);
            if (device is null)
            {
                return ApiErrors.NotFound("Aparelho não encontrado.");
            }

            if (device.IsInternal)
            {
                return ApiErrors.Conflict("Este é o próprio computador; o acesso dele não muda.");
            }

            if (body.Role == DeviceRole.Display && device.Kind is DeviceKind.Phone or DeviceKind.Tablet)
            {
                return ApiErrors.Invalid("O papel de televisão é só para telas.");
            }

            devices.Update(id, body.Name, body.Role);
            return Results.NoContent();
        }).RequireRole(DeviceRole.Admin);

        app.MapDelete("/api/devices/{id}", (string id, DeviceDirectory devices) =>
        {
            var device = devices.Find(id);
            if (device is null)
            {
                return ApiErrors.NotFound("Aparelho não encontrado.");
            }

            if (device.IsInternal)
            {
                return ApiErrors.Conflict("Este é o próprio computador e não pode ser removido.");
            }

            devices.Remove(id);
            return Results.NoContent();
        }).RequireRole(DeviceRole.Admin);

        app.MapPost("/api/pairing/pin", (PairingService pairing) => new { pin = pairing.RegeneratePin() }).RequireRole(DeviceRole.Admin);
    }

    private static IResult Refuse(PairingOutcome outcome)
    {
        var wait = outcome.RetryAfter is { } retry ? Math.Ceiling(retry.TotalSeconds) : (double?)null;
        var (status, code, message) = outcome.Failure switch
        {
            PairingFailure.TooManyAttempts => (StatusCodes.Status429TooManyRequests, "muitas_tentativas", $"Muitas tentativas. Espere {Describe(wait)} ou use o QR Code."),
            PairingFailure.PinDisabled => (StatusCodes.Status403Forbidden, "pin_desligado", "A entrada por PIN está desligada. Use o QR Code da televisão."),
            PairingFailure.ExpiredTicket => (StatusCodes.Status403Forbidden, "qr_vencido", "Este QR Code venceu. Leia de novo o que está na tela."),
            _ when wait is not null => (StatusCodes.Status429TooManyRequests, "muitas_tentativas", $"PIN incorreto. Espere {Describe(wait)} para tentar de novo."),
            _ => (StatusCodes.Status403Forbidden, "pin_incorreto", "PIN incorreto. Confira o número na televisão ou no computador."),
        };
        return Results.Json(new ApiError(code, message, wait), SettingsStore.Json, statusCode: status);
    }

    private static string Describe(double? seconds) => seconds switch
    {
        null => "um pouco",
        < 90 => $"{seconds:0} segundos",
        _ => $"{Math.Ceiling(seconds.Value / 60):0} minutos",
    };

    private static SessionView View(DeviceIdentity? device, SettingsStore settings)
    {
        var server = settings.Get<ServerSettings>();
        return new SessionView(device is not null, device is null ? null : new SessionDevice(device.Id, device.Name, device.Role, device.Kind), server.Name, server.PinEnabled);
    }

    private static string Clean(string? platform)
    {
        var clean = new string([.. (platform ?? "").Where(c => char.IsLetterOrDigit(c) || c is ' ' or '.' or '-')]).Trim();
        return clean.Length switch
        {
            0 => "Navegador",
            > 24 => clean[..24],
            _ => clean,
        };
    }
}
