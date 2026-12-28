using System;
using System.Runtime.InteropServices;
using System.Windows.Automation;

/// Detects whether the active window currently has an editable input control focused.
static class TextFocus
{
    public static bool Active()
    {
        return NativeActive() || UiaActive();
    }

    static bool NativeActive()
    {
        uint thread = Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out uint pid);
        if (thread == 0) return false;
        var info = new Native.GUITHREAD { size = Marshal.SizeOf(typeof(Native.GUITHREAD)) };
        if (!Native.GetGUIThreadInfo(thread, ref info) || info.caret == IntPtr.Zero) return false;
        if (info.caret != info.focus && !Native.IsChild(info.focus, info.caret)) return false;
        return info.rc.r > info.rc.l || info.rc.b > info.rc.t;
    }

    static bool UiaActive()
    {
        try
        {
            var focused = AutomationElement.FocusedElement; if (focused == null) return false;
            var info = focused.Current;
            if (info.ControlType != ControlType.Edit && info.ControlType != ControlType.Document || !info.IsEnabled || info.IsOffscreen) return false;
            if (info.ControlType == ControlType.Document) return focused.TryGetCurrentPattern(ValuePattern.Pattern, out _);
            return focused.TryGetCurrentPattern(ValuePattern.Pattern, out _) || focused.TryGetCurrentPattern(TextPattern.Pattern, out _);
        }
        catch (Exception) { return false; }      // a protected or closing window must never stall the pet
    }
}
