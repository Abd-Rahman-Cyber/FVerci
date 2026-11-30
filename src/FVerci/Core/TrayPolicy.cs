namespace Verci.Core;

/// <summary>Pure policy for deciding whether a close request should hide the main window.</summary>
public static class TrayPolicy
{
    public static bool ShouldHideOnClose(bool minimizeToTray, bool showInTray, bool explicitQuit)
        => !explicitQuit && minimizeToTray && showInTray;
}
