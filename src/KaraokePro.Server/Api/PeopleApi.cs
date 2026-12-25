using KaraokePro.Core.Data;
using KaraokePro.Core.Devices;
using KaraokePro.Core.People;
using KaraokePro.Core.Performances;
using KaraokePro.Core.Settings;
using KaraokePro.Server.Security;

namespace KaraokePro.Server.Api;

public sealed record ParticipantBody(string Name, int? Color);

/// <summary>Cadastro de participantes. O convidado cadastra gente nova e só altera quem ele cadastrou.</summary>
internal static class PeopleApi
{
    private const int MaxAvatarBytes = 1024 * 1024;

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/participants", (ParticipantRepository people) => people.List()).RequireRole(DeviceRole.Guest);

        app.MapGet("/api/participants/{id:long}/profile", (long id, ScoreboardRepository scoreboard)
            => scoreboard.Profile(id) is { } profile ? Results.Json(profile, SettingsStore.Json) : ApiErrors.NotFound("Participante não encontrado.")).RequireRole(DeviceRole.Guest);

        app.MapPost("/api/participants", (ParticipantBody body, HttpContext context, ParticipantRepository people)
            => Guarded(() => people.Add(body.Name, context.RequireDevice().Id, body.Color))).RequireRole(DeviceRole.Guest);

        app.MapPut("/api/participants/{id:long}", (long id, ParticipantBody body, HttpContext context, ParticipantRepository people)
            => Authorize(people, id, context) ?? Guarded(() => people.Update(id, body.Name, body.Color ?? 0))).RequireRole(DeviceRole.Guest);

        app.MapDelete("/api/participants/{id:long}", (long id, HttpContext context, ParticipantRepository people) =>
        {
            if (Authorize(people, id, context) is { } refusal)
            {
                return refusal;
            }

            people.Archive(id);
            return Results.NoContent();
        }).RequireRole(DeviceRole.Guest);

        app.MapPut("/api/participants/{id:long}/avatar", async (long id, HttpContext context, ParticipantRepository people, DataFolder data) =>
        {
            if (Authorize(people, id, context) is { } refusal)
            {
                return refusal;
            }

            var image = await ReadImageAsync(context);
            if (image is null)
            {
                return ApiErrors.Invalid("Envie uma foto JPEG, PNG ou WebP de até 1 MB.");
            }

            var name = Guid.NewGuid().ToString("N") + image.Value.Extension;
            await File.WriteAllBytesAsync(Path.Combine(data.Avatars, name), image.Value.Bytes, context.RequestAborted);
            DeleteQuietly(data, people.SetAvatar(id, name));
            return Results.Json(people.Find(id), SettingsStore.Json);
        }).RequireRole(DeviceRole.Guest);

        app.MapDelete("/api/participants/{id:long}/avatar", (long id, HttpContext context, ParticipantRepository people, DataFolder data) =>
        {
            if (Authorize(people, id, context) is { } refusal)
            {
                return refusal;
            }

            DeleteQuietly(data, people.SetAvatar(id, null));
            return Results.NoContent();
        }).RequireRole(DeviceRole.Guest);
    }

    private static IResult? Authorize(ParticipantRepository people, long id, HttpContext context)
    {
        var person = people.Find(id);
        if (person is null)
        {
            return ApiErrors.NotFound("Participante não encontrado.");
        }

        var device = context.RequireDevice();
        return device.Role >= DeviceRole.Operator || person.CreatedBy == device.Id
            ? null
            : ApiErrors.Forbidden("Só quem cadastrou esta pessoa, ou um operador, pode alterá-la.");
    }

    private static IResult Guarded(Func<Participant?> action)
    {
        try
        {
            return action() is { } person ? Results.Json(person, SettingsStore.Json) : ApiErrors.NotFound("Participante não encontrado.");
        }
        catch (DuplicateParticipantException error)
        {
            return ApiErrors.Conflict(error.Message);
        }
        catch (ArgumentException error)
        {
            return ApiErrors.Invalid(error.Message);
        }
    }

    /// <summary>Confere pelo conteúdo, e não pelo cabeçalho, se é mesmo uma imagem aceita.</summary>
    private static async Task<(byte[] Bytes, string Extension)?> ReadImageAsync(HttpContext context)
    {
        using var content = new MemoryStream();
        var buffer = new byte[32 * 1024];
        int read;
        while ((read = await context.Request.Body.ReadAsync(buffer, context.RequestAborted)) > 0)
        {
            if (content.Length + read > MaxAvatarBytes)
            {
                return null;
            }

            content.Write(buffer, 0, read);
        }

        var bytes = content.ToArray();
        return bytes switch
        {
            [0xFF, 0xD8, 0xFF, ..] => (bytes, ".jpg"),
            [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, ..] => (bytes, ".png"),
            [0x52, 0x49, 0x46, 0x46, _, _, _, _, 0x57, 0x45, 0x42, 0x50, ..] => (bytes, ".webp"),
            _ => null,
        };
    }

    private static void DeleteQuietly(DataFolder data, string? file)
    {
        if (file is null)
        {
            return;
        }

        try
        {
            File.Delete(Path.Combine(data.Avatars, file));
        }
        catch (IOException)
        {
            // Fica para trás uma foto antiga; não atrapalha nada.
        }
    }
}
