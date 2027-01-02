using System.Runtime.InteropServices;
using System.Windows.Interop;
using DinamikAda.Core;

namespace DinamikAda.Services;

/// <summary>Başlat menüsündeki bir uygulama.</summary>
/// <param name="Id">shell:AppsFolder içindeki kimliği.</param>
/// <param name="Path">Masaüstü uygulamasında programın yolu, mağaza uygulamasında boş.</param>
public sealed record AppEntry(string Id, string Name, string Path)
{
    public string Target => @"shell:AppsFolder\" + Id;

    /// <summary>Simgesi okunacak yer.</summary>
    public string Icon { get; init; } = @"shell:AppsFolder\" + Id;

    /// <summary>Açık pencerelerle eşleşen anahtar (<see cref="AppInfo.Key"/> ile aynı biçimde).</summary>
    public string Key => Path.Length > 0 ? Path : Id;
}

/// <summary>Kurulu uygulamaların listesi. Arama ve uygulama ekranı ortak kullanır.</summary>
public sealed class AppCatalog
{
    private static readonly string[] Skip = ["uninstall", "kaldir", "readme", "release notes", "documentation", "website", "web site"];
    private DateTime _readAt;
    private bool _reading;

    public IReadOnlyList<AppEntry> Apps { get; private set; } = [];

    public event Action? Changed;

    /// <summary>Liste eskidiyse arka planda yeniden okur.</summary>
    public void Refresh()
    {
        if (_reading || DateTime.UtcNow - _readAt < TimeSpan.FromMinutes(1)) return;
        _reading = true;
        // Kabuk nesneleri kendi iş parçacığında (STA) güvenle çalışır.
        var thread = new Thread(() =>
        {
            List<AppEntry>? apps = null;
            Safe.Run("Uygulama listesi", () => apps = Read());
            Ui.Post(() =>
            {
                (_reading, _readAt) = (false, DateTime.UtcNow);
                if (apps is null || apps.SequenceEqual(Apps)) return;
                Apps = apps;
                Changed?.Invoke();
            });
        }) { IsBackground = true, Name = "Uygulama listesi" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    internal void Inject(IEnumerable<AppEntry> apps) => (Apps, _readAt) = ([.. apps], DateTime.MaxValue);

    internal static bool IsUseful(string name, string id)
    {
        var folded = TextMatch.Fold(name);
        return name.Length > 0 && !Skip.Any(folded.Contains)
               && !id.StartsWith("http", StringComparison.OrdinalIgnoreCase)
               && System.IO.Path.GetExtension(id).ToLowerInvariant() is not (".url" or ".chm" or ".txt" or ".html" or ".htm" or ".pdf" or ".rtf");
    }

    private static List<AppEntry> Read()
    {
        var apps = new List<AppEntry>();
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        try
        {
            foreach (var item in shell.NameSpace("shell:AppsFolder").Items())
            {
                string name = item.Name, id = item.Path;
                if (!IsUseful(name, id)) continue;
                var path = id.Contains('!') ? "" : item.ExtendedProperty("System.Link.TargetParsingPath") as string ?? "";
                apps.Add(new AppEntry(id, name, path));
            }
        }
        finally
        {
            Marshal.ReleaseComObject(shell);
        }

        var order = Loc.Culture.CompareInfo;
        return [.. apps.DistinctBy(a => a.Name).OrderBy(a => a.Name, Comparer<string>.Create((a, b) => order.Compare(a, b, System.Globalization.CompareOptions.IgnoreCase)))];
    }
}

/// <summary>Windows'un arama dizininden dosya adı arar. Dizin kapalıysa boş döner.</summary>
internal static class FileIndex
{
    public static Task<List<string>> FindAsync(string query, int limit) => Task.Run(() =>
    {
        var files = new List<string>();
        dynamic? connection = null;
        try
        {
            connection = Activator.CreateInstance(Type.GetTypeFromProgID("ADODB.Connection")!)!;
            connection.Open("Provider=Search.CollatorDSO;Extended Properties='Application=Windows';");
            dynamic rows = connection.Execute(Query(query, 200, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
            while (!rows.EOF)
            {
                if (rows.Fields.Item(0).Value is string url && LocalPath(url) is { } path && IsPersonal(path)) files.Add(path);
                rows.MoveNext();
            }

            rows.Close();
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or ArgumentNullException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            Log.Info("Dosya dizini okunamadı: " + e.Message);
        }
        finally
        {
            if (connection is not null)
            {
                try { connection.Close(); } catch (COMException) { /* Hiç açılmamış. */ }
                Marshal.ReleaseComObject(connection);
            }
        }

        // Aynı puandakilerde en son değişen önce gelir, sıralama bunu bozmaz.
        return files.Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(f => TextMatch.Score(query, Path.GetFileNameWithoutExtension(f))).Take(limit).ToList();
    });

    /// <summary>Görünen yol Windows diline göre çevrilmiştir (C:\Kullanıcılar), dosyayı açmak için adres gerekir.</summary>
    internal static string? LocalPath(string url) => url.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ? url[5..].TrimStart('/').Replace('/', '\\') : null;

    /// <summary>Programların kendi dosyaları ve kod kütüphaneleri sonuçları doldurmasın.</summary>
    internal static bool IsPersonal(string path) => !path.Split('\\').Any(p => p.StartsWith('.') || p.ToLowerInvariant() is "appdata" or "node_modules" or "bin" or "obj" or "packages" or "__pycache__" or "site-packages");

    /// <summary>Yazılan metin sorgunun parçası olamasın diye tırnak ve joker karakterler etkisizleştirilir.</summary>
    internal static string Query(string text, int limit, string folder)
    {
        var words = text.Replace("'", "''").Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var names = string.Join(" AND ", words.Select(w => $"System.FileName LIKE '%{w}%'"));
        return $"SELECT TOP {limit} System.ItemUrl FROM SystemIndex WHERE SCOPE='file:{folder.Replace("'", "''").Replace('\\', '/')}' AND {names} ORDER BY System.DateModified DESC";
    }
}

/// <summary>Her uygulamadan çalışan klavye kısayolu.</summary>
public sealed class HotKey : IDisposable
{
    private HwndSource? _source;
    private (uint, uint) _keys;

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint hwnd, int id);

    public event Action? Pressed;

    /// <summary>Başka bir uygulama aynı kısayolu kullanıyorsa false.</summary>
    public bool Works { get; private set; } = true;

    /// <param name="modifiers">1 Alt, 2 Ctrl, 4 Shift, 8 Windows. Tuş 0 ise kısayol kapanır.</param>
    public void Set(uint modifiers, uint key)
    {
        if (_keys == (modifiers, key)) return;
        Dispose();
        _keys = (modifiers, key);
        Works = true;
        if (key == 0) return;
        _source = new HwndSource(new HwndSourceParameters("DinamikAda-kısayol") { ParentWindow = -3, WindowStyle = 0 }); // Yalnızca ileti alan pencere.
        _source.AddHook(Hook);
        Works = RegisterHotKey(_source.Handle, 1, modifiers | 0x4000, key); // 0x4000: basılı tutunca yinelenmesin.
        if (!Works) Log.Info("Kısayol başka bir uygulamada kullanılıyor");
    }

    public void Dispose()
    {
        _keys = default;
        if (_source is null) return;
        UnregisterHotKey(_source.Handle, 1);
        _source.Dispose();
        _source = null;
    }

    private nint Hook(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != 0x312) return 0;
        handled = true;
        Safe.Run("Kısayol", () => Pressed?.Invoke());
        return 0;
    }
}
