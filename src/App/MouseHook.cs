using System.Runtime.InteropServices;
using GrammarFixer.Core;

namespace GrammarFixer;

/// Watches for a double-click on a mark. Everything else passes through untouched.
sealed class MouseHook : IDisposable
{
    readonly Native.HookProc _proc;     // kept in a field so it is not collected while Windows uses it
    readonly nint _hook;
    readonly DoubleClickDetector _clicks;
    readonly Func<Point, bool> _onDoubleClick;
    bool _swallowUp;

    /// <param name="onDoubleClick">Returns true when it takes the click.</param>
    public MouseHook(Func<Point, bool> onDoubleClick)
    {
        _onDoubleClick = onDoubleClick;
        var size = SystemInformation.DoubleClickSize;
        _clicks = new DoubleClickDetector((int)Native.GetDoubleClickTime(), Math.Max(2, size.Width), Math.Max(2, size.Height));
        _proc = Handle;
        _hook = Native.SetWindowsHookExW(14, _proc, Native.GetModuleHandleW(null), 0);
    }

    nint Handle(int code, nint wParam, nint lParam)
    {
        const int leftDown = 0x201, leftUp = 0x202;
        if (code >= 0 && wParam == leftDown)
        {
            var m = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);
            if (_clicks.Down(m.Point.X, m.Point.Y, m.Time) && _onDoubleClick(new Point(m.Point.X, m.Point.Y))) { _swallowUp = true; return 1; }
        }
        else if (code >= 0 && wParam == leftUp && _swallowUp) { _swallowUp = false; return 1; }
        return Native.CallNextHookEx(_hook, code, wParam, lParam);
    }

    public void Dispose() => Native.UnhookWindowsHookEx(_hook);
}
