using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using DinamikAda.Core;
using DinamikAda.Services;

namespace DinamikAda.UI.Mac;

/// <summary>
/// Menü çubuğundaki menülerin içeriği. Windows uygulamalarının kendi menüsü dışarıdan okunamadığı için
/// hepsinde ortak olan komutlar, öndeki uygulamaya bilinen kısayolları gönderilerek çalıştırılır.
/// </summary>
internal sealed class AppMenus(MacShell shell)
{
    private const ushort Ctrl = 0x11, Shift = 0x10, Alt = 0x12, Win = 0x5B, F1 = 0x70, F5 = 0x74, F11 = 0x7A;

    private AppInfo? App => shell.ActiveApp.App;
    private nint Window => shell.ActiveApp.Window;

    public IEnumerable<MenuEntry> System() =>
    [
        new(Loc.T("Bu Bilgisayar Hakkında", "About This PC"), () => Shell.Open("ms-settings:about")),
        MenuEntry.Line,
        new(Loc.T("Sistem Ayarları…", "System Settings…"), () => Shell.Open("ms-settings:")),
        new("Microsoft Store…", () => Shell.Open("ms-windows-store:")),
        new(Loc.T("Dinamik Ada Ayarları…", "Dynamic Island Settings…"), shell.OpenSettings),
        new(Loc.T("Masaüstünü Göster", "Show Desktop"), shell.ToggleDesktop) { Shortcut = "⊞D" },
        new(Loc.T("Widget'ları Düzenle…", "Edit Widgets…"), shell.OpenWidgets),
        MenuEntry.Line,
        new(Loc.T("Son Kullanılan Öğeler", "Recent Items"), () => Shell.Open("shell:recent")),
        new(Loc.T("Çıkmaya Zorla…", "Force Quit…"), () => Shell.Open("taskmgr.exe")) { Shortcut = "⌃⇧Esc" },
        MenuEntry.Line,
        new(Loc.T("Uyku", "Sleep"), () => Desktop.SetSuspendState(false, false, false)),
        new(Loc.T("Yeniden Başlat…", "Restart…"), () => Confirm("\uE777",
            Loc.T("Bilgisayarını şimdi yeniden başlatmak istediğinden emin misin?", "Are you sure you want to restart your computer now?"), Loc.T("Yeniden Başlat", "Restart"), "/r /t 0")),
        new(Loc.T("Kapat…", "Shut Down…"), () => Confirm("\uE7E8",
            Loc.T("Bilgisayarını şimdi kapatmak istediğinden emin misin?", "Are you sure you want to shut down your computer now?"), Loc.T("Kapat", "Shut Down"), "/s /t 0")),
        MenuEntry.Line,
        new(Loc.T("Ekranı Kilitle", "Lock Screen"), () => Desktop.LockWorkStation()) { Shortcut = "⊞L" },
        new(Loc.T("Oturumu Kapat…", "Log Out…"), () => Confirm("\uF3B1",
            Loc.T("Oturumu şimdi kapatmak istediğinden emin misin?", "Are you sure you want to log out now?"), Loc.T("Oturumu Kapat", "Log Out"), "/l")),
    ];

    public IEnumerable<MenuEntry> Application()
    {
        var name = App?.Name ?? "";
        return
        [
            new(Loc.T($"{name} Hakkında", $"About {name}"), About),
            MenuEntry.Line,
            new(Loc.T($"{name} Uygulamasını Gizle", $"Hide {name}"), () => Hide(own: true)),
            new(Loc.T("Diğerlerini Gizle", "Hide Others"), () => Hide(own: false)),
            new(Loc.T("Tümünü Göster", "Show All"), () =>
            {
                foreach (var window in Desktop.AppWindows().Where(Native.IsIconic)) Native.ShowWindow(window, 4);
            }),
            MenuEntry.Line,
            new(Loc.T($"{name} Uygulamasından Çık", $"Quit {name}"), () =>
            {
                foreach (var window in Own()) Desktop.PostMessageW(window, Desktop.WM_CLOSE, 0, 0);
            }),
        ];
    }

    public IEnumerable<MenuEntry> File() => App?.IsExplorer == true
        ?
        [
            new(Loc.T("Yeni Dosya Gezgini Penceresi", "New File Explorer Window"), () => Shell.Open("explorer.exe")) { Shortcut = "⌃N" },
            Key(Loc.T("Yeni Klasör", "New Folder"), "⌃⇧N", Ctrl, Shift, 'N'),
            MenuEntry.Line,
            Key(Loc.T("Özellikler", "Get Info"), "⌥↩", Alt, 0x0D),
            Key(Loc.T("Yeniden Adlandır", "Rename"), "F2", 0x71),
            MenuEntry.Line,
            Close(),
        ]
        :
        [
            Key(Loc.T("Yeni", "New"), "⌃N", Ctrl, 'N'),
            Key(Loc.T("Aç…", "Open…"), "⌃O", Ctrl, 'O'),
            MenuEntry.Line,
            Close(),
            Key(Loc.T("Kaydet", "Save"), "⌃S", Ctrl, 'S'),
            Key(Loc.T("Farklı Kaydet…", "Save As…"), "⌃⇧S", Ctrl, Shift, 'S'),
            MenuEntry.Line,
            Key(Loc.T("Yazdır…", "Print…"), "⌃P", Ctrl, 'P'),
        ];

    public IEnumerable<MenuEntry> Edit()
    {
        // Uçbirimde Ctrl+C çalışan komutu durdurur, kopyalama Shift ile yapılır.
        var terminal = App?.Path.EndsWith("WindowsTerminal.exe", StringComparison.OrdinalIgnoreCase) == true;
        return
        [
            Key(Loc.T("Geri Al", "Undo"), "⌃Z", Ctrl, 'Z'),
            Key(Loc.T("Yinele", "Redo"), "⌃Y", Ctrl, 'Y'),
            MenuEntry.Line,
            Key(Loc.T("Kes", "Cut"), "⌃X", Ctrl, 'X'),
            terminal ? Key(Loc.T("Kopyala", "Copy"), "⌃⇧C", Ctrl, Shift, 'C') : Key(Loc.T("Kopyala", "Copy"), "⌃C", Ctrl, 'C'),
            terminal ? Key(Loc.T("Yapıştır", "Paste"), "⌃⇧V", Ctrl, Shift, 'V') : Key(Loc.T("Yapıştır", "Paste"), "⌃V", Ctrl, 'V'),
            Key(Loc.T("Tümünü Seç", "Select All"), "⌃A", Ctrl, 'A'),
            MenuEntry.Line,
            Key(Loc.T("Bul…", "Find…"), "⌃F", Ctrl, 'F'),
            Key(Loc.T("Dikte Et…", "Start Dictation…"), "⊞H", Win, 'H'),
            Key(Loc.T("Emoji ve Simgeler", "Emoji & Symbols"), "⊞.", Win, 0xBE),
        ];
    }

    public IEnumerable<MenuEntry> View() =>
    [
        Key(Loc.T("Yenile", "Reload"), "F5", F5),
        MenuEntry.Line,
        Key(Loc.T("Gerçek Boyut", "Actual Size"), "⌃0", Ctrl, '0'),
        Key(Loc.T("Büyüt", "Zoom In"), "⌃+", Ctrl, 0xBB),
        Key(Loc.T("Küçült", "Zoom Out"), "⌃−", Ctrl, 0xBD),
        MenuEntry.Line,
        Key(Loc.T("Tam Ekrana Geç", "Enter Full Screen"), "F11", F11),
    ];

    public IEnumerable<MenuEntry> Go()
    {
        MenuEntry Place(string name, string target) => new(name, () => Shell.Open(target));
        return
        [
            Place(Loc.T("Masaüstü", "Desktop"), "shell:Desktop"),
            Place(Loc.T("Belgeler", "Documents"), "shell:Personal"),
            Place(Loc.T("İndirilenler", "Downloads"), "shell:Downloads"),
            Place(Loc.T("Resimler", "Pictures"), "shell:My Pictures"),
            Place(Loc.T("Müzik", "Music"), "shell:My Music"),
            Place(Loc.T("Videolar", "Movies"), "shell:My Video"),
            MenuEntry.Line,
            Place(Loc.T("Bilgisayar", "Computer"), "shell:MyComputerFolder"),
            Place(Loc.T("Ağ", "Network"), "shell:NetworkPlacesFolder"),
            Place(Loc.T("Uygulamalar", "Applications"), "shell:AppsFolder"),
            Place(Loc.T("Çöp Kutusu", "Recycle Bin"), "shell:RecycleBinFolder"),
        ];
    }

    public IEnumerable<MenuEntry> Windows()
    {
        yield return new(Loc.T("Simge Durumuna Küçült", "Minimize"), () => Desktop.Minimize(Window)) { Shortcut = "⊞↓" };
        yield return new(Desktop.IsZoomed(Window) ? Loc.T("Önceki Boyut", "Restore") : Loc.T("Ekranı Kapla", "Zoom"),
            () => Native.ShowWindow(Window, Desktop.IsZoomed(Window) ? 9 : 3)) { Shortcut = "⊞↑" };
        yield return Key(Loc.T("Pencereyi Ekranın Soluna Döşe", "Tile Window to Left of Screen"), "⊞←", Win, 0x25);
        yield return Key(Loc.T("Pencereyi Ekranın Sağına Döşe", "Tile Window to Right of Screen"), "⊞→", Win, 0x27);
        yield return MenuEntry.Line;
        yield return Key(Loc.T("Tüm Pencereler", "Mission Control"), "⊞Tab", Win, 0x09);
        var own = Own().Take(12).ToList();
        if (own.Count == 0) yield break;
        yield return MenuEntry.Line;
        foreach (var window in own)
            yield return new(Desktop.Title(window), () => Desktop.Activate(window)) { Checked = window == Window };
    }

    public IEnumerable<MenuEntry> Help() => [Key(Loc.T($"{App?.Name} Yardımı", $"{App?.Name} Help"), "F1", F1)];

    public IEnumerable<MenuEntry> Battery()
    {
        var power = shell.Island.Power;
        yield return MenuEntry.Note(Loc.T($"Pil: {Loc.Percent(power.Ratio)}", $"Battery: {Loc.Percent(power.Ratio)}"));
        yield return MenuEntry.Note(power.PluggedIn ? Loc.T("Güç Kaynağı: Güç Adaptörü", "Power Source: Power Adapter") : Loc.T("Güç Kaynağı: Pil", "Power Source: Battery"));
        yield return MenuEntry.Line;
        yield return new(Loc.T("Yüzdeyi Göster", "Show Percentage"), () => shell.Island.Store.Update(s => s.MenuBarBatteryPercent = !s.MenuBarBatteryPercent)) { Checked = shell.Island.Settings.MenuBarBatteryPercent };
        yield return new(Loc.T("Pil Ayarları…", "Battery Settings…"), () => Shell.Open("ms-settings:batterysaver"));
    }

    public IEnumerable<MenuEntry> Network()
    {
        var network = shell.Network;
        yield return MenuEntry.Note(network.Kind switch
        {
            NetworkKind.Wifi => "Wi‑Fi",
            NetworkKind.Ethernet => Loc.T("Kablolu bağlantı", "Ethernet"),
            _ => Loc.T("İnternet bağlantısı yok", "No internet connection"),
        });
        if (network.Name.Length > 0) yield return new(network.Name, () => Shell.Open("ms-availablenetworks:")) { Checked = true };
        yield return MenuEntry.Line;
        yield return new(Loc.T("Diğer Ağlar…", "Other Networks…"), () => Shell.Open("ms-availablenetworks:"));
        yield return new(Loc.T("Ağ Ayarları…", "Network Settings…"), () => Shell.Open("ms-settings:network"));
    }

    private MenuEntry Close() => Key(Loc.T("Pencereyi Kapat", "Close Window"), "⌃W", Ctrl, 'W');

    private static MenuEntry Key(string text, string shortcut, params ushort[] keys) => new(text, () => Desktop.Send(keys)) { Shortcut = shortcut };

    /// <summary>Öndeki uygulamanın bütün pencereleri.</summary>
    private IEnumerable<nint> Own() => Desktop.AppWindows().Where(w => AppInfo.Of(w)?.Key == App?.Key);

    private void Hide(bool own)
    {
        foreach (var window in Desktop.AppWindows())
            if (!Native.IsIconic(window) && AppInfo.Of(window)?.Key == App?.Key == own) Desktop.Minimize(window);
    }

    private void Confirm(string glyph, string title, string action, string arguments) => shell.Alert(new MacAlert(glyph, title, Loc.T("Kaydetmediğin değişiklikler varsa önce onları kaydet.", "Save any unsaved changes first."),
        (action, true, () =>
        {
            shell.Popups.Close();
            using var _ = Process.Start(new ProcessStartInfo("shutdown.exe", arguments) { CreateNoWindow = true, UseShellExecute = false });
        }),
        (Loc.T("Vazgeç", "Cancel"), false, shell.Popups.Close)));

    private void About()
    {
        if (App is not { } app) return;
        var (version, copyright) = ("", "");
        try
        {
            var info = FileVersionInfo.GetVersionInfo(app.Path);
            (version, copyright) = (info.ProductVersion?.Split('+')[0] ?? "", info.LegalCopyright ?? "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { /* Yalnızca adı gösterilir. */ }

        var image = new Image { Width = 84, Height = 84, Margin = new Thickness(0, 0, 0, 12) };
        global::System.Windows.Media.RenderOptions.SetBitmapScalingMode(image, global::System.Windows.Media.BitmapScalingMode.HighQuality);
        IconService.Load(app.IsStore ? @"shell:AppsFolder\" + app.Key : app.Path, icon => image.Source = icon);
        var panel = new StackPanel { Width = 260, Margin = new Thickness(20, 24, 20, 24), Children = { image } };
        foreach (var (text, size, weight, brush) in new[] { (app.Name, 15.0, FontWeights.Bold, "Fg"), (version.Length > 0 ? Loc.T($"Sürüm {version}", $"Version {version}") : "", 11.5, FontWeights.Normal, "Fg"), (copyright, 10.5, FontWeights.Normal, "FgDim") })
        {
            if (text.Length == 0) continue;
            var block = MacStyle.Text(text, size, weight, brush);
            block.TextAlignment = TextAlignment.Center;
            block.TextWrapping = TextWrapping.Wrap;
            block.Margin = new Thickness(0, 0, 0, 6);
            panel.Children.Add(block);
        }

        shell.Alert(panel);
    }
}
