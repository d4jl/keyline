namespace AutoClicker.App.Services;

/// <summary>
/// Suspends the engine's global hotkeys while a hotkey capture box is listening,
/// and restores the previous state afterwards. Also lets the shell ignore its own
/// shortcuts (Ctrl+1/2/3) during capture.
/// </summary>
public static class HotkeyCaptureScope
{
    private static int _depth;
    private static bool _previous;

    public static bool IsActive => _depth > 0;

    public static void Enter()
    {
        if (_depth++ > 0)
        {
            return;
        }

        try
        {
            var engine = App.HotkeyEngine;
            if (engine is not null)
            {
                _previous = engine.IsHotkeySuspended;
                engine.IsHotkeySuspended = true;
            }
        }
        catch
        {
            // The engine may be unavailable during shutdown; capture still works locally.
        }
    }

    public static void Exit()
    {
        if (_depth == 0)
        {
            return;
        }

        if (--_depth > 0)
        {
            return;
        }

        try
        {
            var engine = App.HotkeyEngine;
            if (engine is not null)
            {
                engine.IsHotkeySuspended = _previous;
            }
        }
        catch
        {
            // Ignore engine failures while releasing capture.
        }
    }
}
