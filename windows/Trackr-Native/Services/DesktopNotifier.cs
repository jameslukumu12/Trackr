using System.Runtime.InteropServices;

namespace Trackr.Native.Services;

/// <summary>Small native Windows notification-area helper for Trackr desktop alerts.</summary>
public sealed class DesktopNotifier : IDisposable
{
    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;
    private const uint NifInfo = 0x00000010;
    private const uint NiifInfo = 0x00000001;
    private readonly IntPtr _windowHandle;
    private bool _added;

    public DesktopNotifier(IntPtr windowHandle)
    {
        _windowHandle = windowHandle;
        if (_windowHandle == IntPtr.Zero) return;
        var data = CreateData();
        data.uFlags = NifIcon | NifTip;
        data.hIcon = LoadIcon(IntPtr.Zero, new IntPtr(32516)); // IDI_INFORMATION
        data.szTip = "Trackr";
        _added = Shell_NotifyIcon(NimAdd, ref data);
    }

    public void Show(string title, string message)
    {
        if (!_added || string.IsNullOrWhiteSpace(message)) return;
        var data = CreateData();
        data.uFlags = NifInfo;
        data.szInfoTitle = Clip(title, 63);
        data.szInfo = Clip(message, 255);
        data.dwInfoFlags = NiifInfo;
        data.uTimeoutOrVersion = 6000;
        Shell_NotifyIcon(NimModify, ref data);
    }

    private NOTIFYICONDATA CreateData() => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _windowHandle,
        uID = 1,
        szTip = "Trackr",
        szInfo = "",
        szInfoTitle = ""
    };

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];

    public void Dispose()
    {
        if (!_added) return;
        var data = CreateData();
        Shell_NotifyIcon(NimDelete, ref data);
        _added = false;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIcon(uint dwMessage, ref NOTIFYICONDATA lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadIcon(IntPtr hInstance, IntPtr lpIconName);
}
