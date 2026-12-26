using System.Runtime.Versioning;
using KaraokePro.Core.Media;

namespace KaraokePro.Core.Tests;

/// <summary>Os programas que o karaokê abre.</summary>
public sealed class MediaToolsTests
{
    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void Karaoke_morto_a_forca_leva_junto_o_que_ele_abriu()
    {
        using var process = MediaTools.Start(MediaTools.Locate().Ffmpeg!, ["-hide_banner", "-loglevel", "error", "-re", "-f", "lavfi", "-i", "anullsrc", "-t", "30", "-f", "null", "-"]);
        try
        {
            Assert.True(ChildProcesses.Owns(process));
        }
        finally
        {
            MediaTools.KillQuietly(process);
        }
    }
}

internal sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute() => Skip = OperatingSystem.IsWindows() ? null : "Só existe no Windows.";
}
