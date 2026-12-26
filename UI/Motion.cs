using System.Runtime.InteropServices;

namespace GameApp.UI;

/// <summary>Follows the Windows setting "Animation effects".</summary>
public static unsafe class Motion
{
    private const uint GetClientAreaAnimation = 0x1042;

    public static bool Enabled { get; } = Read();

    private static bool Read()
    {
        int on;
        return SystemParametersInfo(GetClientAreaAnimation, 0, &on, 0) == 0 || on != 0;
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern int SystemParametersInfo(uint action, uint size, int* value, uint flags);
}
