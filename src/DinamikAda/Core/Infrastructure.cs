using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;
using Microsoft.Win32;

namespace DinamikAda.Core;

public static class AppPaths
{
    /// <summary>Testler ve geliştirici araçları gerçek ayarlara dokunmasın diye değiştirilebilir.</summary>
    public static string Root { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DinamikAda");

    public static string Settings => Path.Combine(Root, "settings.json");
    public static string Shelf => Path.Combine(Root, "shelf.json");
    public static string ShelfText => Path.Combine(Root, "shelf");
    public static string Pins => Path.Combine(Root, "pins.dat");
    public static string LogFile => Path.Combine(Root, "log.txt");
}

/// <summary>Boyutu sınırlı, asla hata fırlatmayan günlük.</summary>
public static class Log
{
    private const long MaxBytes = 512 * 1024;
    private static readonly Lock Gate = new();

    public static int ErrorCount { get; private set; }

    public static void Info(string message) => Write("BİLGİ", message);

    public static void Error(string message, Exception? e = null)
    {
        ErrorCount++;
        Write("HATA ", e is null ? message : $"{message}: {e.GetType().Name} 0x{e.HResult:X8} {e.Message}\n{e.StackTrace}");
    }

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppPaths.Root);
                var file = new FileInfo(AppPaths.LogFile);
                if (file.Exists && file.Length > MaxBytes)
                    File.Move(file.FullName, file.FullName + ".eski", true);
                File.AppendAllText(AppPaths.LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {level} {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Günlük yazılamıyor diye uygulama durmamalı.
        }
    }
}

/// <summary>Bir parçanın hatasının diğerlerini etkilememesi için sarmalayıcılar.</summary>
public static class Safe
{
    public static void Run(string what, Action action)
    {
        try { action(); }
        catch (Exception e) { Log.Error(what, e); }
    }

    public static async Task RunAsync(string what, Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Error(what, e); }
    }

    /// <summary>Sonucu beklenmeyen işler için. Hata günlüğe düşer, uygulamaya sıçramaz.</summary>
    public static void Forget(string what, Func<Task> action) => _ = RunAsync(what, action);
}

public static class Ui
{
    public static void Post(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted) return;
        dispatcher.BeginInvoke(DispatcherPriority.Normal, () => Safe.Run("Arayüz güncellemesi", action));
    }
}

public static class Loc
{
    public static bool IsTurkish { get; private set; } = true;

    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("tr-TR");

    public static void Apply(AppLanguage language)
    {
        IsTurkish = language switch
        {
            AppLanguage.Turkish => true,
            AppLanguage.English => false,
            _ => CultureInfo.InstalledUICulture.TwoLetterISOLanguageName == "tr"
                 || CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr",
        };
        Culture = CultureInfo.GetCultureInfo(IsTurkish ? "tr-TR" : "en-US");
    }

    public static string T(string tr, string en) => IsTurkish ? tr : en;

    /// <summary>Türkçede yüzde işareti başa gelir.</summary>
    public static string Percent(double ratio)
    {
        var n = (int)Math.Round(Math.Clamp(ratio, 0, 1) * 100);
        return IsTurkish ? $"%{n}" : $"{n}%";
    }

    /// <summary>100'ü aşabilen oranlar için.</summary>
    public static string Percent2(double ratio) => IsTurkish ? $"%{ratio * 100:0}" : $"{ratio * 100:0}%";
}

/// <summary>XAML içinde iki dilli metin: {c:Tr 'Ayarlar', 'Settings'}</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TrExtension(string tr, string en) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.T(tr, en);
}

/// <summary>Windows ile birlikte başlatma kaydı.</summary>
public static class StartupManager
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "DinamikAda";

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(Name) is string;
        }
    }

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(Name, $"\"{Environment.ProcessPath}\" --startup");
        else key.DeleteValue(Name, false);
    }
}
