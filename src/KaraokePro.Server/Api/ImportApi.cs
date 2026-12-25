using KaraokePro.Core.Devices;
using KaraokePro.Core.Library;
using KaraokePro.Core.Library.Import;
using KaraokePro.Core.Settings;
using KaraokePro.Server.Library;
using KaraokePro.Server.Security;

namespace KaraokePro.Server.Api;

public sealed record FoldersBody(IReadOnlyList<LibraryFolder> Folders, bool? DemoSongs);

public sealed record ScanBody(bool? RereadAll);

/// <summary>Pastas da biblioteca, varredura e correção de músicas, no painel.</summary>
internal static class ImportApi
{
    private const int MaxFolders = 50;

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPut("/api/library/folders", (FoldersBody body, SettingsStore settings) =>
        {
            if (body.Folders.Count > MaxFolders)
            {
                return ApiErrors.Invalid($"São aceitas até {MaxFolders} pastas.");
            }

            var known = settings.Get<LibrarySettings>().Folders?.Select(f => f.Path).ToHashSet() ?? [];
            // Uma pasta já cadastrada pode estar ausente (pen drive); uma nova precisa existir.
            if (body.Folders.FirstOrDefault(f => !Path.IsPathFullyQualified(f.Path.Trim()) || (!known.Contains(f.Path) && !Directory.Exists(f.Path))) is { } wrong)
            {
                return ApiErrors.Invalid($"A pasta \"{wrong.Path}\" não existe neste computador.");
            }

            settings.Update<LibrarySettings>(s => s with { Folders = body.Folders, DemoSongs = body.DemoSongs ?? s.DemoSongs });
            return Results.NoContent();
        }).RequireRole(DeviceRole.Admin);

        app.MapPost("/api/library/scan", (ScanBody body, LibraryService library) =>
        {
            library.RequestScan(body.RereadAll == true);
            return Results.NoContent();
        }).RequireRole(DeviceRole.Admin);

        app.MapGet("/api/library/problems", (LibraryService library) => library.Problems()).RequireRole(DeviceRole.Admin);

        // Escolha de pasta feita na própria tela: funciona também de outro computador.
        app.MapGet("/api/library/browse", (string? path) => Browse(path)).RequireRole(DeviceRole.Admin);

        app.MapPut("/api/songs/{id:long}", (long id, SongEdit body, SongRepository songs) =>
        {
            if (string.IsNullOrWhiteSpace(body.Title) || string.IsNullOrWhiteSpace(body.Artist))
            {
                return ApiErrors.Invalid("Preencha o título e o artista.");
            }

            var edit = body with { LyricsOffsetMs = Math.Clamp(body.LyricsOffsetMs, -10_000, 10_000), Year = body.Year is > 1000 and < 3000 ? body.Year : null };
            return songs.Edit(id, edit) ? Results.NoContent() : ApiErrors.NotFound("Essa música não está mais na biblioteca.");
        }).RequireRole(DeviceRole.Operator);
    }

    private static IResult Browse(string? path)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
        if (string.IsNullOrWhiteSpace(path))
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var music = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
            var roots = new[] { music, home }.Where(p => p.Length > 0 && Directory.Exists(p)).Distinct().Select(p => new { name = Path.GetFileName(p), path = p })
                .Concat(DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType is not (DriveType.Ram or DriveType.Unknown)).Select(d => new { name = DriveName(d), path = d.RootDirectory.FullName }));
            return Results.Json(new { path = (string?)null, parent = (string?)null, folders = roots, files = 0 }, SettingsStore.Json);
        }

        if (!Path.IsPathFullyQualified(path) || !Directory.Exists(path))
        {
            return ApiErrors.NotFound("Essa pasta não existe neste computador.");
        }

        var full = Path.GetFullPath(path);
        return Results.Json(
            new
            {
                path = (string?)full,
                parent = Path.GetDirectoryName(full),
                folders = Directory.EnumerateDirectories(full, "*", options).Order(StringComparer.CurrentCultureIgnoreCase).Take(1000).Select(p => new { name = Path.GetFileName(p), path = p }),
                files = Directory.EnumerateFiles(full, "*", options).Count(SongGrouper.IsInteresting),
            },
            SettingsStore.Json);
    }

    private static string DriveName(DriveInfo drive)
    {
        try
        {
            return string.IsNullOrEmpty(drive.VolumeLabel) || drive.VolumeLabel == drive.Name ? drive.Name : $"{drive.VolumeLabel} ({drive.Name.TrimEnd('\\')})";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return drive.Name;
        }
    }
}
