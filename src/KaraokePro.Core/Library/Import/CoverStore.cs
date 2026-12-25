using System.Security.Cryptography;
using KaraokePro.Core.Data;
using KaraokePro.Core.Media;

namespace KaraokePro.Core.Library.Import;

/// <summary>Capas reduzidas para as listas, nomeadas pelo conteúdo: a mesma imagem é guardada uma vez.</summary>
public sealed class CoverStore(DataFolder data, MediaTools tools)
{
    private const int Size = 512;
    private const int LargestOriginal = 600 * 1024;
    private const int LargestInput = 30 * 1024 * 1024;

    /// <returns>O nome do arquivo na pasta de capas, ou nulo se a imagem não servir.</returns>
    public async Task<string?> SaveAsync(byte[] image, CancellationToken cancellation = default)
    {
        if (image.Length is < 64 or > LargestInput || Extension(image) is not { } original)
        {
            return null;
        }

        var name = Convert.ToHexStringLower(SHA256.HashData(image))[..24];
        foreach (var known in new[] { ".jpg", original })
        {
            if (File.Exists(Path.Combine(data.Covers, name + known)))
            {
                return name + known;
            }
        }

        var small = await tools.ShrinkImageAsync(image, Size, cancellation);
        if (small is null && image.Length > LargestOriginal)
        {
            return null;
        }

        var file = name + (small is null ? original : ".jpg");
        var temporary = Path.Combine(data.Covers, $"{name}.{Guid.NewGuid():N}.tmp");
        await File.WriteAllBytesAsync(temporary, small ?? image, cancellation);
        File.Move(temporary, Path.Combine(data.Covers, file), overwrite: true);
        return file;
    }

    /// <summary>Apaga capas que nenhuma música usa mais.</summary>
    public void RemoveUnused(IReadOnlySet<string> used)
    {
        foreach (var path in Directory.EnumerateFiles(data.Covers))
        {
            if (used.Contains(Path.GetFileName(path)))
            {
                continue;
            }

            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
                // Sendo enviada a algum aparelho agora; sai na próxima limpeza.
            }
        }
    }

    private static string? Extension(ReadOnlySpan<byte> image) => image switch
    {
        [0xFF, 0xD8, 0xFF, ..] => ".jpg",
        [0x89, 0x50, 0x4E, 0x47, ..] => ".png",
        [0x52, 0x49, 0x46, 0x46, _, _, _, _, 0x57, 0x45, 0x42, 0x50, ..] => ".webp",
        _ => null,
    };
}
