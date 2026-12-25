using System.Runtime.InteropServices;

namespace KaraokePro.Audio.Devices;

/// <summary>Linha de execução de áudio: no Windows, registrada no agendador multimídia como "Pro Audio".</summary>
internal static partial class AudioThread
{
    public static Thread Start(string name, Action body)
    {
        var thread = new Thread(() =>
        {
            var task = OperatingSystem.IsWindows() ? Boost() : 0;
            try
            {
                body();
            }
            finally
            {
                if (task != 0)
                {
                    AvRevertMmThreadCharacteristics(task);
                }
            }
        })
        {
            Name = name,
            IsBackground = true,
            Priority = ThreadPriority.Highest,
        };
        thread.Start();
        return thread;
    }

    private static nint Boost()
    {
        uint index = 0;
        return AvSetMmThreadCharacteristics("Pro Audio", ref index);
    }

    [LibraryImport("avrt.dll", EntryPoint = "AvSetMmThreadCharacteristicsW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint AvSetMmThreadCharacteristics(string task, ref uint index);

    [LibraryImport("avrt.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AvRevertMmThreadCharacteristics(nint handle);
}
