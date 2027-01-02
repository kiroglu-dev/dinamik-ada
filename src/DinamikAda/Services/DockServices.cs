using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using DinamikAda.Core;

namespace DinamikAda.Services;

/// <summary>
/// Dock açıkken Windows görev çubuğunu gizler. Uygulama nasıl kapanırsa kapansın çubuk geri gelir:
/// normal kapanışta burada, çökme veya zorla kapatmada bekleyen küçük koruma süreci tarafından.
/// </summary>
public sealed class TaskbarService : IDisposable
{
    private static readonly string[] Own = ["Shell_TrayWnd", "Shell_SecondaryTrayWnd", "TopLevelWindowForOverflowXamlIsland", "NotifyIconOverflowWindow", "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow"];
    private bool _hidden, _autoHide;
    private DateTime _peekUntil;

    public bool IsHidden => _hidden;
    public bool IsPeeking => _hidden && DateTime.UtcNow < _peekUntil;

    public event Action? PeekChanged;

    private static string StateFile(string root) => Path.Combine(root, "taskbar.state");

    public void Hide()
    {
        if (!_hidden)
        {
            _hidden = true;
            // Önceki kopya geri getiremeden kapandıysa asıl ayar dosyada yazılıdır.
            _autoHide = ReadState(AppPaths.Root)?.AutoHide ?? Desktop.TaskbarAutoHide;
            Directory.CreateDirectory(AppPaths.Root);
            File.WriteAllText(StateFile(AppPaths.Root), $"{Environment.ProcessId} {(_autoHide ? 1 : 0)}");
            StartGuard();
            // Otomatik gizlenen çubuk yer kaplamaz; yoksa altta boş bir şerit kalırdı.
            Desktop.TaskbarAutoHide = true;
        }

        Refresh();
    }

    /// <summary>Windows çubuğu kendiliğinden geri gösterebilir, düzenli olarak yeniden gizlenir.</summary>
    public void Refresh()
    {
        if (!_hidden) return;
        if (_peekUntil != default)
        {
            if (Own.Contains(Native.ClassName(Native.GetForegroundWindow()))) _peekUntil = DateTime.UtcNow.AddSeconds(1.5);
            if (DateTime.UtcNow < _peekUntil) return;
            _peekUntil = default;
            PeekChanged?.Invoke();
        }

        foreach (var bar in Bars())
            if (Native.IsWindowVisible(bar)) Native.ShowWindow(bar, 0);
    }

    /// <summary>Bildirim alanındaki simgelere ulaşmak için çubuğu kısa süre gösterir.</summary>
    public void Peek()
    {
        if (!_hidden) return;
        _peekUntil = DateTime.UtcNow.AddSeconds(3);
        foreach (var bar in Bars()) Native.ShowWindow(bar, 8);
        PeekChanged?.Invoke();
        Desktop.Send(0x5B, 'B'); // Win+B odağı bildirim alanına verir, çubuk odak ondayken açık kalır.
    }

    public void Dispose()
    {
        if (!_hidden) return;
        _hidden = false;
        _peekUntil = default;
        Restore(AppPaths.Root, Environment.ProcessId);
    }

    /// <summary>Ayrı süreçte çalışır: uygulama kapanınca çubuğu, hâlâ gizliyse geri getirir.</summary>
    public static void Guard(int pid, string root)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            process.WaitForExit();
        }
        catch (ArgumentException)
        {
            // Çoktan kapanmış.
        }

        Restore(root, pid);
    }

    /// <param name="pid">Yalnızca bu sürecin gizlediği çubuk geri getirilir. Boşsa kim gizlediyse gizlesin.</param>
    public static void Restore(string root, int? pid)
    {
        if (ReadState(root) is not { } state || (pid is { } owner && state.Pid != owner)) return;
        foreach (var bar in Bars()) Native.ShowWindow(bar, 8);
        Desktop.TaskbarAutoHide = state.AutoHide;
        File.Delete(StateFile(root));
    }

    internal static (int Pid, bool AutoHide)? ReadState(string root)
    {
        try
        {
            return File.ReadAllText(StateFile(root)).Split(' ') is [var pid, var auto] && int.TryParse(pid, out var id) ? (id, auto.Trim() == "1") : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void StartGuard()
    {
        if (Environment.ProcessPath is not { } path) return;
        using var _ = Process.Start(new ProcessStartInfo(path) { ArgumentList = { "--guard", Environment.ProcessId.ToString(), AppPaths.Root }, UseShellExecute = false });
    }

    private static List<nint> Bars()
    {
        var bars = new List<nint>();
        if (Desktop.FindWindowW("Shell_TrayWnd", null) is var main and not 0) bars.Add(main);
        for (nint next = 0; (next = Desktop.FindWindowExW(0, next, "Shell_SecondaryTrayWnd", null)) != 0;) bars.Add(next);
        return bars;
    }
}

/// <summary>Açık pencereleri uygulamalara göre gruplar. Süreç bilgisi pencere başına bir kez okunur.</summary>
internal sealed class WindowTracker
{
    private Dictionary<(nint, uint), AppInfo?> _known = [];

    public List<(AppInfo App, List<nint> Windows)> Read()
    {
        var next = new Dictionary<(nint, uint), AppInfo?>();
        var apps = new List<(AppInfo App, List<nint> Windows)>();
        foreach (var hwnd in Desktop.AppWindows())
        {
            Native.GetWindowThreadProcessId(hwnd, out var pid);
            var key = (hwnd, pid);
            var app = next[key] = _known.TryGetValue(key, out var known) ? known : AppInfo.Of(hwnd);
            if (app is null) continue;
            var index = apps.FindIndex(a => a.App.Key.Equals(app.Key, StringComparison.OrdinalIgnoreCase));
            if (index < 0) apps.Add((app, [hwnd]));
            else apps[index].Windows.Add(hwnd);
        }

        _known = next;
        return apps;
    }
}

/// <summary>Windows görev çubuğuna sabitlenmiş uygulamalar, Dock'un ilk içeriği olur.</summary>
internal static class TaskbarPins
{
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLink
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int max, nint data, uint flags);
    }

    public static List<DockPin> Read()
    {
        var pins = new List<DockPin>();
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
        if (!Directory.Exists(folder)) return pins;
        foreach (var file in new DirectoryInfo(folder).GetFiles("*.lnk").OrderBy(f => f.CreationTimeUtc))
        {
            if (Resolve(file.FullName) is not { Length: > 0 } path || path.EndsWith(@"\explorer.exe", StringComparison.OrdinalIgnoreCase)) continue;
            pins.Add(new DockPin { Key = path, Target = file.FullName, Name = Path.GetFileNameWithoutExtension(file.Name) });
        }

        return pins;
    }

    public static string Resolve(string shortcut)
    {
        object? link = null;
        try
        {
            link = new ShellLink();
            ((IPersistFile)link).Load(shortcut, 0);
            var path = new StringBuilder(1024);
            ((IShellLink)link).GetPath(path, path.Capacity, 0, 0);
            return path.ToString();
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or ArgumentException or InvalidCastException)
        {
            return "";
        }
        finally
        {
            if (link is not null) Marshal.ReleaseComObject(link);
        }
    }
}

internal static class RecycleBin
{
    public const string Target = "shell:RecycleBinFolder";

    [StructLayout(LayoutKind.Sequential)]
    private struct SHQUERYRBINFO { public int Size; public long Bytes, Items; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHQueryRecycleBinW(string? root, ref SHQUERYRBINFO info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHEmptyRecycleBinW(nint hwnd, string? root, uint flags);

    public static bool HasItems
    {
        get
        {
            var info = new SHQUERYRBINFO { Size = Marshal.SizeOf<SHQUERYRBINFO>() };
            return SHQueryRecycleBinW(null, ref info) == 0 && info.Items > 0;
        }
    }

    /// <summary>Windows'un kendi onay penceresi açılır, onaysız hiçbir şey silinmez.</summary>
    public static void Empty() => Safe.Forget("Çöp sepetini boşaltma", () => Task.Run(() => SHEmptyRecycleBinW(0, null, 0)));
}
