using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace KaraokePro.Desktop;

/// <summary>O que depende diretamente do Windows: energia, início automático e navegador padrão.</summary>
internal static partial class WindowsIntegration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "KaraokePro";
    private const int RestoreCommand = 9;

    [Flags]
    private enum ExecutionState : uint
    {
        SystemRequired = 0x1,
        DisplayRequired = 0x2,
        Continuous = 0x80000000,
    }

    /// <summary>O registro do Windows é a única fonte: o instalador e o painel mexem na mesma chave.</summary>
    public static bool StartsWithWindows
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunValue) is not null;
        }

        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value)
            {
                key.SetValue(RunValue, $"\"{Environment.ProcessPath}\" --bandeja");
            }
            else
            {
                key.DeleteValue(RunValue, throwOnMissingValue: false);
            }
        }
    }

    /// <summary>Vale para a thread que chama; por isso, sempre a das janelas.</summary>
    public static void KeepAwake(bool enabled) => SetThreadExecutionState(enabled
        ? ExecutionState.Continuous | ExecutionState.SystemRequired | ExecutionState.DisplayRequired
        : ExecutionState.Continuous);

    /// <summary>Tira uma janela da barra de tarefas do jeito que ela estava, inclusive ocupando a tela toda.</summary>
    public static void Restore(nint window) => ShowWindow(window, RestoreCommand);

    public static void OpenInBrowser(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();

    [LibraryImport("kernel32.dll")]
    private static partial ExecutionState SetThreadExecutionState(ExecutionState state);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint window, int command);
}
