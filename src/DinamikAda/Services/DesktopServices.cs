using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DinamikAda.Core;
using Windows.Networking.Connectivity;

namespace DinamikAda.Services;

/// <summary>Bir ekranın bulanıklaştırılmış, küçültülmüş görüntüsü. Buzlu cam yüzeyler kendi yerlerine denk gelen parçayı çizer.</summary>
public sealed class Backdrop
{
    private const int Factor = 8, Radius = 4;
    private readonly byte[] _pixels;
    private readonly int _width, _height;
    private readonly MonitorInfo _monitor;

    private Backdrop(MonitorInfo monitor, byte[] pixels, int width, int height)
    {
        _monitor = monitor;
        (_width, _height) = (width, height);
        _pixels = Blur.Apply(pixels, width, height, Radius, 1.5);
        Image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, _pixels, width * 4);
        Image.Freeze();
    }

    public BitmapSource Image { get; }

    /// <summary>Ekranda o an görünen her şey.</summary>
    public static Backdrop FromScreen(MonitorInfo m)
    {
        var (w, h) = Size(m);
        return new Backdrop(m, Desktop.Capture(m.X, m.Y, m.Width, m.Height, w, h) ?? Solid(w, h, Color.FromRgb(0x60, 0x60, 0x66)), w, h);
    }

    /// <summary>Yalnızca duvar kâğıdı.</summary>
    public static Backdrop FromWallpaper(MonitorInfo m)
    {
        var (w, h) = Size(m);
        return new Backdrop(m, Wallpaper.Render(m, w, h), w, h);
    }

    internal static Backdrop FromBrush(MonitorInfo m, Brush brush)
    {
        var (w, h) = Size(m);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawRectangle(brush, null, new Rect(0, 0, w, h));
        return new Backdrop(m, Wallpaper.Pixels(visual, w, h), w, h);
    }

    /// <summary>Ekran pikseli olarak verilen alanı kaplayacak fırça.</summary>
    public ImageBrush Brush(Rect screen)
    {
        var (sx, sy) = ((double)_width / _monitor.Width, (double)_height / _monitor.Height);
        var brush = new ImageBrush(Image)
        {
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect((screen.X - _monitor.X) * sx, (screen.Y - _monitor.Y) * sy, Math.Max(0.1, screen.Width * sx), Math.Max(0.1, screen.Height * sy)),
            Stretch = Stretch.Fill,
        };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        brush.Freeze();
        return brush;
    }

    public double Luminance(Rect screen) => Blur.Luminance(_pixels, _width, _height,
        (int)((screen.X - _monitor.X) * _width / _monitor.Width), (int)((screen.Y - _monitor.Y) * _height / _monitor.Height),
        (int)(screen.Width * _width / _monitor.Width), (int)Math.Ceiling(screen.Height * _height / _monitor.Height));

    private static (int, int) Size(MonitorInfo m) => (Math.Max(8, m.Width / Factor), Math.Max(8, m.Height / Factor));

    private static byte[] Solid(int w, int h, Color color)
    {
        var pixels = new byte[w * h * 4];
        for (var i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (color.B, color.G, color.R, 255);
        return pixels;
    }
}

/// <summary>Duvar kâğıdını Windows'un yerleştirdiği gibi küçük boyutta çizer.</summary>
public static class Wallpaper
{
    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitor, [MarshalAs(UnmanagedType.LPWStr)] string path);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitor);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint index);
        uint GetMonitorDevicePathCount();
        [PreserveSig] int GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitor, out Native.RECT rect);
        void SetBackgroundColor(uint color);
        uint GetBackgroundColor();
        void SetPosition(int position);
        int GetPosition();
    }

    public static byte[] Render(MonitorInfo monitor, int width, int height)
    {
        var (path, position, color) = Find(monitor);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var area = new Rect(0, 0, width, height);
            dc.DrawRectangle(new SolidColorBrush(color), null, area);
            if (Load(path, width) is { } image)
            {
                dc.PushClip(new RectangleGeometry(area));
                var (iw, ih) = ((double)image.PixelWidth, (double)image.PixelHeight);
                var scale = position == 3 ? Math.Min(width / iw, height / ih) : Math.Max(width / iw, height / ih);
                var size = position == 2 ? area.Size : new Size(iw * scale, ih * scale);
                dc.DrawImage(image, new Rect(new Point((width - size.Width) / 2, (height - size.Height) / 2), size));
                dc.Pop();
            }
        }

        return Pixels(visual, width, height);
    }

    internal static byte[] Pixels(Visual visual, int width, int height)
    {
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels = new byte[width * height * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);
        return pixels;
    }

    private static (string Path, int Position, Color Color) Find(MonitorInfo monitor)
    {
        var copy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
        object? instance = null;
        try
        {
            instance = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("C2CF3110-460E-4FC1-B9D0-8A1C0CCE9B0A"))!);
            var wallpaper = (IDesktopWallpaper)instance!;
            var (path, raw) = ("", wallpaper.GetBackgroundColor());
            for (uint i = 0; i < wallpaper.GetMonitorDevicePathCount(); i++)
            {
                var id = wallpaper.GetMonitorDevicePathAt(i);
                if (wallpaper.GetMonitorRECT(id, out var r) != 0 || r.Left != monitor.X || r.Top != monitor.Y) continue;
                path = wallpaper.GetWallpaper(id);
                break;
            }

            if (path.Length == 0) path = wallpaper.GetWallpaper(null);
            return (path, wallpaper.GetPosition(), Color.FromRgb((byte)raw, (byte)(raw >> 8), (byte)(raw >> 16)));
        }
        catch (Exception e) when (e is COMException or InvalidCastException or FileNotFoundException)
        {
            return (copy, 4, Color.FromRgb(0x30, 0x40, 0x60));
        }
        finally
        {
            if (instance is not null) Marshal.ReleaseComObject(instance);
        }
    }

    private static BitmapSource? Load(string path, int width)
    {
        if (!File.Exists(path)) return null;
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Images.Decode(file, width * 2);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException)
        {
            return null;
        }
    }
}

/// <summary>Bir pencerenin ait olduğu uygulama.</summary>
/// <param name="Key">Aynı uygulamanın pencerelerini birleştirir: mağaza uygulamasında kimlik, diğerlerinde dosya yolu.</param>
public sealed record AppInfo(string Key, string Name, string Path, bool IsStore)
{
    public bool IsExplorer => Path.EndsWith(@"\explorer.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>Uygulamayı yeniden açmak ve simgesini okumak için.</summary>
    public string LaunchTarget => IsStore ? @"shell:AppsFolder\" + Key : Path;

    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);

    public static AppInfo? Of(nint hwnd)
    {
        if (hwnd == 0) return null;
        var pid = Desktop.OwnerPid(hwnd);
        var path = Desktop.ProcessPath(pid);
        if (Native.ClassName(hwnd) == "ApplicationFrameWindow" && Desktop.AppId(hwnd) is { Length: > 0 } id)
            return new AppInfo(id, Desktop.Title(hwnd).Split(" - ")[^1], path, true);
        // Paket klasörünün adında sürüm numarası vardır, güncellemeden sonra da aynı uygulama sayılsın.
        if (path.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) && Desktop.PackagedAppId(pid) is { Length: > 0 } package)
            return new AppInfo(package, NameOf(path), path, true);
        return path.Length == 0 ? null : new AppInfo(path, NameOf(path), path, false);
    }

    public static string NameOf(string path)
    {
        if (path.EndsWith(@"\explorer.exe", StringComparison.OrdinalIgnoreCase)) return Loc.T("Dosya Gezgini", "File Explorer");
        if (Names.TryGetValue(path, out var known)) return known;
        var name = "";
        try { name = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim() ?? ""; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { /* Dosya adı kullanılır. */ }
        if (name.Length is 0 or > 40) name = System.IO.Path.GetFileNameWithoutExtension(path);
        return Names[path] = name;
    }
}

/// <summary>Öndeki uygulama. Ada, menüler ve görev çubuğu öne geçince son uygulama geçerli kalır.</summary>
public sealed class ActiveAppService
{
    public AppInfo? App { get; private set; }
    public nint Window { get; private set; }
    public nint Monitor { get; private set; }

    public event Action? Changed;

    public void Update()
    {
        var hwnd = Native.GetForegroundWindow();
        if (hwnd == 0) return;
        var desktop = Native.ClassName(hwnd) is "Progman" or "WorkerW";
        if (!desktop && !Desktop.IsAppWindow(hwnd)) return;
        var app = AppInfo.Of(hwnd);
        var monitor = Native.MonitorFromWindow(hwnd, 2);
        if (app is null || (app == App && hwnd == Window && monitor == Monitor)) return;
        (App, Window, Monitor) = (app, hwnd, monitor);
        Changed?.Invoke();
    }

    internal void Inject(AppInfo app, nint monitor) => (App, Monitor) = (app, monitor);
}

public enum NetworkKind { None, Ethernet, Wifi }

/// <summary>İnternet bağlantısının türü, adı ve çekim gücü (0-3).</summary>
public sealed class NetworkService : IDisposable
{
    private Timer? _timer;
    private int _busy;

    public NetworkKind Kind { get; private set; }
    public string Name { get; private set; } = "";
    public int Level { get; private set; }

    public event Action? Changed;

    public void Start()
    {
        if (_timer is not null) return;
        _timer = new Timer(_ => Poll(), null, 0, 5000);
        NetworkInformation.NetworkStatusChanged += OnStatus;
    }

    public void Dispose()
    {
        if (_timer is null) return;
        NetworkInformation.NetworkStatusChanged -= OnStatus;
        _timer.Dispose();
        _timer = null;
    }

    internal void Inject(NetworkKind kind, string name, int level) => (Kind, Name, Level) = (kind, name, level);

    private void OnStatus(object sender) => Poll();

    private void Poll()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var (kind, name, level) = (NetworkKind.None, "", 0);
            if (NetworkInformation.GetInternetConnectionProfile() is { } profile)
            {
                kind = profile.IsWlanConnectionProfile ? NetworkKind.Wifi : NetworkKind.Ethernet;
                name = profile.ProfileName;
                level = (profile.GetSignalBars() ?? 5) switch { >= 4 => 3, >= 2 => 2, _ => 1 };
            }

            if ((kind, name, level) == (Kind, Name, Level)) return;
            Ui.Post(() =>
            {
                (Kind, Name, Level) = (kind, name, level);
                Changed?.Invoke();
            });
        }
        catch (Exception)
        {
            // Ağ hizmeti yeniden başlarken sorgu hata verebilir, sonraki turda düzelir.
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }
}
