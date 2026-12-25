using GrammarFixer.Core;

namespace GrammarFixer;

/// Describes the program the user is working in.
static class ForegroundApp
{
    static uint _pid; static string _path = "";

    public static AppInfo? Get(out nint window)
    {
        window = Native.GetForegroundWindow();
        if (window == 0) return null;
        Native.GetWindowThreadProcessId(window, out uint pid);
        if (pid == 0 || pid == Environment.ProcessId) return null;
        if (pid != _pid) (_pid, _path) = (pid, ProcessPath(pid));
        return new AppInfo(Path.GetFileNameWithoutExtension(_path), _path, Native.WindowTitle(window), ScreenState(window));
    }

    static string ProcessPath(uint pid)
    {
        nint process = Native.OpenProcess(0x1000, false, pid);
        if (process == 0) return "";
        var name = new char[1024]; int size = name.Length;
        bool ok = Native.QueryFullProcessImageNameW(process, 0, name, ref size);
        Native.CloseHandle(process);
        return ok ? new string(name, 0, size) : "";
    }

    static Core.Screen ScreenState(nint window)
    {
        if (Native.SHQueryUserNotificationState(out int state) == 0 && state == 3) return Core.Screen.Direct3DExclusive;
        if (!Native.GetWindowRect(window, out var r) || Native.ClassName(window) is "Progman" or "WorkerW") return Core.Screen.Normal;
        var screen = System.Windows.Forms.Screen.FromHandle(window).Bounds;
        const int style = -16, caption = 0xC00000, maximized = 0x1000000;
        int look = Native.GetWindowLongW(window, style);
        bool covers = r.Left <= screen.Left && r.Top <= screen.Top && r.Right >= screen.Right && r.Bottom >= screen.Bottom;
        return covers && (look & caption) != caption && (look & maximized) == 0 ? Core.Screen.FullScreen : Core.Screen.Normal;
    }
}
