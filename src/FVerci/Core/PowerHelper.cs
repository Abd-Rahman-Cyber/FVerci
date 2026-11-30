using System.Runtime.InteropServices;

namespace Verci.Core;

/// <summary>
/// Manages Windows display sleep prevention ("Keep the screen awake").
/// </summary>
public static partial class PowerHelper
{
    [Flags]
    private enum ExecutionState : uint
    {
        ES_AWAYMODE_REQUIRED = 0x00000040,
        ES_CONTINUOUS = 0x80000000,
        ES_DISPLAY_REQUIRED = 0x00000002,
        ES_SYSTEM_REQUIRED = 0x00000001
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint SetThreadExecutionState(ExecutionState esFlags);

    public static void SetKeepScreenAwake(bool keepAwake)
    {
        var flags = keepAwake
            ? ExecutionState.ES_CONTINUOUS | ExecutionState.ES_DISPLAY_REQUIRED | ExecutionState.ES_SYSTEM_REQUIRED
            : ExecutionState.ES_CONTINUOUS;
        SetThreadExecutionState(flags);
        AppLogger.Info($"power: keep screen awake = {keepAwake}");
    }
}
