using System.Runtime.InteropServices;

namespace HoliestFluffiness;

// Win32 calls needed by more than one feature. Single-use imports stay next to their caller.
internal static class NativeMethods
{
    internal const uint WM_CLOSE   = 0x0010;
    internal const uint WM_KEYDOWN = 0x0100;
    internal const uint WM_KEYUP   = 0x0101;

    [DllImport("user32.dll")]
    internal static extern nint SendMessage(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CloseHandle(nint handle);
}
