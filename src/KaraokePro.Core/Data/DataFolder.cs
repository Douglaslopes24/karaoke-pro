namespace KaraokePro.Core.Data;

/// <summary>Pastas de dados do servidor, fora da pasta do programa.</summary>
public sealed class DataFolder(string root)
{
    public string Root { get; } = Path.GetFullPath(root);

    public string Covers => Ensure("capas");

    public string Avatars => Ensure("avatares");

    /// <summary>Arquivos que podem ser refeitos: vídeos preparados para o navegador e afins.</summary>
    public string Cache => Ensure("preparados");

    private string Ensure(string name)
    {
        var path = Path.Combine(Root, name);
        Directory.CreateDirectory(path);
        return path;
    }
}
