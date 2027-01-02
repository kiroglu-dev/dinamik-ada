namespace DinamikAda.Core;

/// <summary>Kurulum ekranındaki seçimler. Ayarlardaki ayrıntıları bozmadan parçaları açıp kapatır.</summary>
public sealed record MacSetup(bool MenuBar, bool Dock, bool Widgets, bool Search, bool Launchpad)
{
    public static MacSetup Full { get; } = new(true, true, true, true, true);
    public static MacSetup IslandOnly { get; } = new(false, false, false, false, false);

    // Arama büyüteçle veya kısayolla, uygulama ekranı Dock'tan açılır; açacak yer yoksa kapalı sayılırlar.
    public static MacSetup From(Settings s) =>
        new(s.MacMenuBar, s.MacDock, s.MacWidgets, s.SearchKey != SearchKey.Off || s.MacSearch && s.MacMenuBar, s.MacLaunchpad && s.MacDock);

    public void ApplyTo(Settings s)
    {
        var before = From(s);
        s.SetMenuBar(MenuBar);
        (s.MacDock, s.MacWidgets) = (Dock, Widgets);
        if (Search != before.Search)
        {
            s.MacSearch = Search;
            s.SearchKey = !Search ? SearchKey.Off : s.SearchKey == SearchKey.Off ? SearchKey.AltSpace : s.SearchKey;
        }
        else if (!Search) s.MacSearch = false;

        s.MacLaunchpad = Launchpad;
        s.FirstRunDone = true;
    }
}
