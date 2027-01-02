using System.Runtime.InteropServices;
using System.Text;

namespace DinamikAda.Core;

/// <summary>macOS görünümünün kullandığı masaüstü çağrıları: kenar çubukları, pencereler, tuş gönderme, ekran görüntüsü.</summary>
public static class Desktop
{
    public const int WM_CLOSE = 0x10, WM_NULL = 0;
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x08000000;
    private const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOACTIVATE = 0x10, SWP_NOOWNERZORDER = 0x200;

    public delegate nint HookProc(int code, nint wParam, nint lParam);
    private delegate bool WindowProc(nint hwnd, nint data);

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA { public int Size; public nint Window; public uint Message, Edge; public Native.RECT Rect; public nint Param; }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct INPUT
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(12)] public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPERTYKEY { public Guid Format; public uint Id; }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PROPVARIANT { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public nint Pointer; }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(in PROPERTYKEY key, out PROPVARIANT value);
    }

    [DllImport("shell32.dll")] private static extern nuint SHAppBarMessage(uint message, ref APPBARDATA data);
    [DllImport("shell32.dll")] private static extern int SHGetPropertyStoreForWindow(nint hwnd, in Guid id, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? store);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PROPVARIANT value);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint hwnd, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowProc proc, nint data);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(nint parent, WindowProc proc, nint data);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, uint command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint hwnd, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern nint FindWindowW(string? name, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern nint FindWindowExW(nint parent, nint after, string? name, string? title);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] public static extern bool PostMessageW(nint hwnd, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] public static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] public static extern bool IsZoomed(nint hwnd);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] public static extern bool LockWorkStation();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessageW(string name);
    [DllImport("powrprof.dll")] public static extern bool SetSuspendState(bool hibernate, bool force, bool disableWake);
    [DllImport("user32.dll", SetLastError = true)] public static extern nint SetWindowsHookExW(int kind, HookProc proc, nint module, uint thread);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] public static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);
    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageNameW(nint process, uint flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetApplicationUserModelId(nint process, ref int size, StringBuilder id);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(nint item);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(nint dc, int mode);
    [DllImport("gdi32.dll")] private static extern bool StretchBlt(nint to, int x, int y, int w, int h, nint from, int fx, int fy, int fw, int fh, uint operation);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, in BITMAPINFOHEADER info, uint usage, out nint bits, nint section, uint offset);

    public static nint Module => GetModuleHandleW(null);

    /// <summary>Opak bir pencereyi bütünüyle saydamlaştırır (0..1). Saydam WPF penceresinden çok daha hızlıdır.</summary>
    public static void SetAlpha(nint hwnd, double alpha)
    {
        if (hwnd == 0) return;
        var style = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        if ((style & 0x80000) == 0) SetWindowLongPtr(hwnd, GWL_EXSTYLE, style | 0x80000);
        SetLayeredWindowAttributes(hwnd, 0, (byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255), 2);
    }

    /// <summary>Gezgin yeniden başlayınca bütün pencerelere gönderilir; kenar çubuklarının kaydı o anda silinmiştir.</summary>
    public static readonly uint ExplorerRestarted = RegisterWindowMessageW("TaskbarCreated");

    // Kenar çubuğu: Windows'un görev çubuğu gibi yer ayırır, ekranı kaplatılan pencereler altına girmez.

    public enum Edge : uint { Top = 1, Bottom = 3 }

    public const int AppBarMoved = 1;

    public sealed class AppBar(nint hwnd, Edge edge, uint message) : IDisposable
    {
        private bool _registered;
        private Native.RECT _last;

        /// <summary>Yeri ayırır, çubuğun ekrandaki gerçek yerini döner.</summary>
        public Native.RECT Reserve(MonitorInfo m, int thickness)
        {
            var data = Data();
            if (!_registered)
            {
                SHAppBarMessage(0, ref data);
                _registered = true;
            }

            data.Edge = (uint)edge;
            data.Rect = new Native.RECT { Left = m.X, Right = m.X + m.Width, Top = m.Y, Bottom = m.Y + m.Height };
            Fit(ref data.Rect);
            SHAppBarMessage(2, ref data); // Başka çubuk varsa Windows yeri kaydırır.
            Fit(ref data.Rect);
            // Yer aynıysa yeniden ayırma: iki ekrandaki çubuklar birbirine sürekli haber verip dururdu.
            if (data.Rect.Equals(_last)) return _last;
            _last = data.Rect;
            SHAppBarMessage(3, ref data);
            return _last = data.Rect;

            void Fit(ref Native.RECT r)
            {
                if (edge == Edge.Top) r.Bottom = r.Top + thickness;
                else r.Top = r.Bottom - thickness;
            }
        }

        public void Dispose()
        {
            if (!_registered) return;
            _registered = false;
            _last = default;
            var data = Data();
            SHAppBarMessage(1, ref data);
        }

        private APPBARDATA Data() => new() { Size = Marshal.SizeOf<APPBARDATA>(), Window = hwnd, Message = message };
    }

    /// <summary>Görev çubuğunun otomatik gizlenme durumu.</summary>
    public static bool TaskbarAutoHide
    {
        get
        {
            var data = new APPBARDATA { Size = Marshal.SizeOf<APPBARDATA>() };
            return (SHAppBarMessage(4, ref data) & 1) != 0;
        }
        set
        {
            var data = new APPBARDATA { Size = Marshal.SizeOf<APPBARDATA>(), Window = FindWindowW("Shell_TrayWnd", null), Param = value ? 1 : 0 };
            SHAppBarMessage(10, ref data);
        }
    }

    /// <summary>Pencereyi, üstte kalan başka bir pencerenin hemen altına koyar.</summary>
    public static void KeepUnder(nint hwnd, nint above) =>
        SetWindowPos(hwnd, above, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);

    // Masaüstü katmanı

    public static bool IsDesktop(nint hwnd) => hwnd != 0 && Native.ClassName(hwnd) is "Progman" or "WorkerW";

    public static void SendToBottom(nint hwnd)
    {
        // Üstte olma özelliği kalkmadan en alta inemez.
        SetWindowPos(hwnd, -2, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        SetWindowPos(hwnd, 1, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    /// <summary>Sırasını değiştirmeden taşır.</summary>
    public static void Move(nint hwnd, int x, int y, int w, int h) => SetWindowPos(hwnd, 0, x, y, w, h, 4 | SWP_NOACTIVATE | SWP_NOOWNERZORDER);

    /// <summary>"Masaüstünü göster" sırasında masaüstü bütün pencerelerin önüne geçer.</summary>
    public static bool IsBehindDesktop(nint hwnd)
    {
        for (var i = 0; i < 1000 && (hwnd = GetWindow(hwnd, 3)) != 0; i++)
            if (Native.IsWindowVisible(hwnd) && IsDesktop(hwnd)) return true;
        return false;
    }

    // Pencereler

    public static string Title(nint hwnd)
    {
        var text = new StringBuilder(256);
        return GetWindowTextW(hwnd, text, text.Capacity) > 0 ? text.ToString() : "";
    }

    public static string ProcessPath(uint pid)
    {
        var process = OpenProcess(0x1000, false, pid);
        if (process == 0) return "";
        try
        {
            var size = 1024;
            var path = new StringBuilder(size);
            return QueryFullProcessImageNameW(process, 0, path, ref size) ? path.ToString() : "";
        }
        finally
        {
            CloseHandle(process);
        }
    }

    /// <summary>Mağaza paketinden çalışan sürecin uygulama kimliği, değilse boş.</summary>
    public static string PackagedAppId(uint pid)
    {
        var process = OpenProcess(0x1000, false, pid);
        if (process == 0) return "";
        try
        {
            var size = 512;
            var id = new StringBuilder(size);
            return GetApplicationUserModelId(process, ref size, id) == 0 ? id.ToString() : "";
        }
        finally
        {
            CloseHandle(process);
        }
    }

    /// <summary>Alt+Tab'da görünen pencereler, en son kullanılan başta.</summary>
    public static List<nint> AppWindows()
    {
        var list = new List<nint>();
        EnumWindows((hwnd, _) =>
        {
            if (IsAppWindow(hwnd)) list.Add(hwnd);
            return true;
        }, 0);
        return list;
    }

    public static bool IsAppWindow(nint hwnd)
    {
        if (!Native.IsWindowVisible(hwnd)) return false;
        var style = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        if ((style & WS_EX_APPWINDOW) == 0 && ((style & (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)) != 0 || GetWindow(hwnd, 4) != 0)) return false;
        // Gizlenmiş (cloaked) pencereler: arka plandaki mağaza uygulamaları ve diğer sanal masaüstleri.
        if (DwmGetWindowAttribute(hwnd, 14, out var cloaked, sizeof(int)) == 0 && cloaked != 0) return false;
        return Native.ClassName(hwnd) is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") && Title(hwnd).Length > 0;
    }

    /// <summary>Mağaza uygulamaları ortak bir çerçeve sürecinde durur; asıl süreç içteki penceredir.</summary>
    public static uint OwnerPid(nint hwnd)
    {
        Native.GetWindowThreadProcessId(hwnd, out var pid);
        if (Native.ClassName(hwnd) != "ApplicationFrameWindow") return pid;
        var (frame, found) = (pid, pid);
        EnumChildWindows(hwnd, (child, _) =>
        {
            Native.GetWindowThreadProcessId(child, out var inner);
            if (inner == frame) return true;
            found = inner;
            return false;
        }, 0);
        return found;
    }

    /// <summary>Pencerenin uygulama kimliği (AppUserModelId), yoksa boş.</summary>
    public static string AppId(nint hwnd)
    {
        if (SHGetPropertyStoreForWindow(hwnd, new Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), out var store) != 0 || store is null) return "";
        try
        {
            var key = new PROPERTYKEY { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };
            if (store.GetValue(key, out var value) != 0) return "";
            var id = value.Type == 31 ? Marshal.PtrToStringUni(value.Pointer) ?? "" : "";
            PropVariantClear(ref value);
            return id;
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }

    /// <summary>Küçültülmüşse geri açar ve öne getirir.</summary>
    public static void Activate(nint hwnd)
    {
        if (Native.IsIconic(hwnd)) Native.ShowWindow(hwnd, 9);
        // Windows öne getirmeye yalnızca son girdiyi alan sürece izin verir; boş bir Alt vuruşu bunu sağlar.
        if (!Native.SetForegroundWindow(hwnd) || Native.GetForegroundWindow() != hwnd)
        {
            Send(0x12);
            Native.SetForegroundWindow(hwnd);
        }
    }

    public static void Minimize(nint hwnd) => Native.ShowWindow(hwnd, 6);

    /// <summary>Öndeki uygulamaya tuş birleşimi gönderir, örneğin Ctrl+C. Tuşlar sırayla basılır, ters sırayla bırakılır.</summary>
    public static void Send(params ushort[] keys)
    {
        var inputs = new List<INPUT>();
        foreach (var key in keys) inputs.Add(new INPUT { Type = 1, Key = key, Flags = Extended(key) });
        foreach (var key in keys.Reverse()) inputs.Add(new INPUT { Type = 1, Key = key, Flags = Extended(key) | 2 });
        SendInput((uint)inputs.Count, [.. inputs], Marshal.SizeOf<INPUT>());

        static uint Extended(ushort key) => key is >= 0x21 and <= 0x2E or 0x5B or 0x5C ? 1u : 0u;
    }

    // Ekran görüntüsü

    /// <summary>Ekranın küçültülmüş görüntüsü. Yalnızca menülerin buzlu cam arka planı için bellekte kullanılır.</summary>
    public static byte[]? Capture(int x, int y, int width, int height, int outWidth, int outHeight)
    {
        var screen = GetDC(0);
        if (screen == 0) return null;
        var memory = CreateCompatibleDC(screen);
        nint bitmap = 0, old = 0;
        try
        {
            var info = new BITMAPINFOHEADER { Size = Marshal.SizeOf<BITMAPINFOHEADER>(), Width = outWidth, Height = -outHeight, Planes = 1, BitCount = 32 };
            bitmap = CreateDIBSection(memory, info, 0, out var bits, 0, 0);
            if (bitmap == 0) return null;
            old = SelectObject(memory, bitmap);
            SetStretchBltMode(memory, 4); // HALFTONE: küçültürken pikselleri ortalar.
            if (!StretchBlt(memory, 0, 0, outWidth, outHeight, screen, x, y, width, height, 0x00CC0020)) return null;
            var pixels = new byte[outWidth * outHeight * 4];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            return pixels;
        }
        finally
        {
            if (old != 0) SelectObject(memory, old);
            if (bitmap != 0) DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(0, screen);
        }
    }
}
