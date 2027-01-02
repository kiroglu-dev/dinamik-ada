namespace DinamikAda.Core;

/// <summary>Uygulama ekranındaki ızgara. Ekran küçüldükçe sütun ve satır azalır, simgeler hep sığar.</summary>
public readonly record struct LaunchGrid(int Columns, int Rows, double CellWidth, double CellHeight, double Icon)
{
    public int PerPage => Columns * Rows;

    public static LaunchGrid Fit(double width, double height)
    {
        var columns = Math.Clamp((int)(width / 120), 2, 7);
        var rows = Math.Clamp((int)(height / 112), 1, 5);
        var (w, h) = (Math.Max(1, width) / columns, Math.Max(1, height) / rows);
        return new LaunchGrid(columns, rows, w, h, Math.Clamp(Math.Min(w * 0.6, h - 44), 24, 96));
    }

    public int Pages(int count) => Math.Max(1, (count + PerPage - 1) / PerPage);

    public int PageOf(int index) => Math.Max(0, index) / PerPage;

    /// <summary>Öğenin kendi sayfasındaki sütunu ve satırı.</summary>
    public (int Column, int Row) Cell(int index) => (index % PerPage % Columns, index % PerPage / Columns);

    /// <summary>Ok tuşuyla gidilecek öğe. Sağ ve sol sayfalar arasında geçer, yukarı ve aşağı sayfada kalır.</summary>
    public int Move(int index, int dx, int dy, int count)
    {
        if (count == 0) return -1;
        if (index < 0) return 0;
        var (column, row) = Cell(index);
        if (dx != 0)
        {
            var (page, next) = (PageOf(index), column + dx);
            if (next >= 0 && next < Columns) return index + dx < count ? index + dx : index;
            // Yandaki sayfanın aynı satırı; o satır boşsa son öğe.
            page += dx;
            if (page < 0 || page >= Pages(count)) return index;
            return Math.Min(page * PerPage + row * Columns + (dx > 0 ? 0 : Columns - 1), count - 1);
        }

        if (row + dy < 0 || row + dy >= Rows) return index;
        var target = index + dy * Columns;
        if (target < count) return target;
        // Alt satır yarımsa son öğeye iner.
        return dy > 0 && Cell(count - 1).Row > row && PageOf(count - 1) == PageOf(index) ? count - 1 : index;
    }
}
