using System.Runtime.InteropServices;
using DinamikAda.Core;
using Microsoft.Win32;
using Windows.Devices.Radios;

namespace DinamikAda.Services;

/// <summary>Wi‑Fi ve Bluetooth alıcılarını açıp kapatır. Yalnızca Denetim Merkezi açıkken sorgulanır.</summary>
public sealed class RadioService
{
    /// <summary>Boşsa bilgisayarda yok veya Windows izin vermedi.</summary>
    public bool? Wifi { get; private set; }
    public bool? Bluetooth { get; private set; }

    public event Action? Changed;

    public void Refresh() => Safe.Forget("Alıcı durumu", async () =>
    {
        var (wifi, bluetooth) = await Task.Run(async () =>
        {
            if (await Radio.RequestAccessAsync() != RadioAccessStatus.Allowed) return (null, null);
            var radios = await Radio.GetRadiosAsync();
            return (State(radios, RadioKind.WiFi), State(radios, RadioKind.Bluetooth));
        });
        Ui.Post(() =>
        {
            (Wifi, Bluetooth) = (wifi, bluetooth);
            Changed?.Invoke();
        });
    });

    public void SetWifi(bool on)
    {
        Wifi = on; // Arayüz beklemeden tepki versin, gerçek durum birazdan okunur.
        Set(RadioKind.WiFi, on);
    }

    public void SetBluetooth(bool on)
    {
        Bluetooth = on;
        Set(RadioKind.Bluetooth, on);
    }

    internal void Inject(bool? wifi, bool? bluetooth) => (Wifi, Bluetooth) = (wifi, bluetooth);

    private void Set(RadioKind kind, bool on)
    {
        Changed?.Invoke();
        Safe.Forget("Alıcıyı açma", async () =>
        {
            await Task.Run(async () =>
            {
                foreach (var radio in await Radio.GetRadiosAsync())
                {
                    if (radio.Kind != kind) continue;
                    var result = await radio.SetStateAsync(on ? RadioState.On : RadioState.Off);
                    if (result != RadioAccessStatus.Allowed) Log.Info($"Windows {kind} değişikliğine izin vermedi: {result}");
                }
            });
            Ui.Post(Refresh);
        });
    }

    private static bool? State(IReadOnlyList<Radio> radios, RadioKind kind)
    {
        var own = radios.Where(r => r.Kind == kind).ToList();
        return own.Count == 0 ? null : own.Any(r => r.State == RadioState.On);
    }
}

/// <summary>Windows'un açık ve koyu teması.</summary>
internal static class WindowsTheme
{
    private const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessageTimeoutW(nint hwnd, uint message, nint wParam, string lParam, uint flags, uint timeout, out nint result);

    public static void SetDark(bool dark)
    {
        Write(dark, Personalize);
        // Açık uygulamalar temayı bu duyuruyla yeniler. Yanıt vermeyen bir pencere arayüzü bekletmesin.
        Safe.Forget("Tema duyurusu", () => Task.Run(() => SendMessageTimeoutW(0xFFFF, 0x1A, 0, "ImmersiveColorSet", 2, 300, out _)));
    }

    internal static void Write(bool dark, string path)
    {
        using var key = Registry.CurrentUser.CreateSubKey(path);
        foreach (var name in new[] { "AppsUseLightTheme", "SystemUsesLightTheme" }) key.SetValue(name, dark ? 0 : 1, RegistryValueKind.DWord);
    }
}
