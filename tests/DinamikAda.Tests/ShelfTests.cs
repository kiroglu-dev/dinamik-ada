using System.Windows;
using DinamikAda.Core;
using DinamikAda.Services;

// Ayar yolu ortak olduğu için testler sırayla çalışır.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace DinamikAda.Tests;

public class ShelfTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ada-raf-" + Guid.NewGuid().ToString("N"));
    private readonly string _file;

    public ShelfTests()
    {
        AppPaths.Root = Path.Combine(_folder, "uygulama");
        Directory.CreateDirectory(_folder);
        _file = Path.Combine(_folder, "belge.txt");
        File.WriteAllText(_file, "önemli");
    }

    public void Dispose()
    {
        try { Directory.Delete(_folder, true); }
        catch (IOException) { /* Küçük resim okuması dosyayı kısa süre tutabilir. */ }
    }

    [Fact]
    public void Removing_and_clearing_never_touch_the_users_file()
    {
        var shelf = new ShelfService();
        Assert.Equal(1, shelf.Add([_file]));
        shelf.Remove(shelf.Items[0]);
        Assert.True(File.Exists(_file));
        shelf.Add([_file]);
        shelf.Clear();
        Assert.Equal("önemli", File.ReadAllText(_file));
    }

    [Fact]
    public void Dropped_text_becomes_a_file_that_is_cleaned_up()
    {
        var shelf = new ShelfService();
        Assert.Equal(1, shelf.AddText("merhaba"));
        var path = shelf.Items[0].Path;
        Assert.Equal("merhaba", File.ReadAllText(path));
        shelf.Remove(shelf.Items[0]);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Ignores_duplicates_missing_files_and_blank_text()
    {
        var shelf = new ShelfService();
        Assert.Equal(1, shelf.Add([_file, _file.ToUpperInvariant(), Path.Combine(_folder, "yok.txt")]));
        Assert.Equal(0, shelf.AddText("   "));
    }

    [Fact]
    public void Survives_restart_and_skips_deleted_files()
    {
        var second = Path.Combine(_folder, "ikinci.txt");
        File.WriteAllText(second, "");
        new ShelfService().Add([_file, second]);
        File.Delete(second);
        var again = new ShelfService();
        again.Load();
        Assert.Equal([_file], again.Items.Select(i => i.Path));

        File.WriteAllText(AppPaths.Shelf, "{ bozuk");
        var broken = new ShelfService();
        broken.Load();
        Assert.Empty(broken.Items);
    }

    [Fact]
    public void Accepts_dropped_files_through_the_real_clipboard_format()
    {
        var added = 0;
        var thread = new Thread(() => added = new ShelfService().Accept(new DataObject(DataFormats.FileDrop, new[] { _file })));
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Equal(1, added);
    }
}
