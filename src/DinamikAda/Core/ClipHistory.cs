using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media;

namespace DinamikAda.Core;

public enum ClipKind { Text, Link, Color, Image, Files }

public sealed class ClipEntry(ClipKind kind, string text)
{
    public ClipKind Kind { get; } = kind;

    /// <summary>Metnin kendisi; resimde boyut, dosyada satır satır yollar.</summary>
    public string Text { get; } = text;
    public byte[]? Png { get; init; }
    public ImageSource? Thumbnail { get; init; }
    public DateTime At { get; set; }
    public bool Pinned { get; set; }

    /// <summary>Aynı içeriğin ikinci kez eklenmesini önleyen anahtar.</summary>
    public string Key { get; init; } = $"{(kind is ClipKind.Image or ClipKind.Files ? kind : ClipKind.Text)}:{text}";

    public string[] Files => Kind == ClipKind.Files ? Text.Split('\n') : [];

    /// <summary>Tek satırlık kısa önizleme.</summary>
    public string Preview
    {
        get
        {
            if (Kind == ClipKind.Files)
            {
                var names = Files.Select(f => Path.GetFileName(f.TrimEnd('\\'))).ToArray();
                return names.Length == 1 ? names[0] : Loc.T($"{names.Length} dosya: ", $"{names.Length} files: ") + string.Join(", ", names.Take(4));
            }

            var head = Text.Length > 400 ? Text[..400] : Text;
            return string.Join(' ', head.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        }
    }
}

/// <summary>
/// Kopyalananların listesi. Yalnızca bellekte durur; diske sadece sabitlenen metinler, şifreli olarak yazılır.
/// </summary>
public sealed partial class ClipHistory
{
    public const int Limit = 40, ImageLimit = 10, MaxText = 1_000_000;
    private readonly List<ClipEntry> _items = [];

    /// <summary>Önce sabitlenenler, sonra en yeniden eskiye.</summary>
    public IReadOnlyList<ClipEntry> Items => [.. _items.OrderByDescending(i => i.Pinned).ThenByDescending(i => i.At)];
    public int Count => _items.Count;

    public static ClipEntry? FromText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxText) return null;
        var trimmed = text.Trim();
        var kind = ColorPattern().IsMatch(trimmed) ? ClipKind.Color
            : trimmed.Length < 2048 && !trimmed.Any(char.IsWhiteSpace) && Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
              && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) ? ClipKind.Link
            : ClipKind.Text;
        return new ClipEntry(kind, text);
    }

    /// <summary>Aynısı varsa onu başa alır. Yeni bir öğe eklendiyse true döner.</summary>
    public bool Add(ClipEntry entry, DateTime now)
    {
        if (_items.FirstOrDefault(i => i.Key == entry.Key) is { } same)
        {
            same.At = now;
            return false;
        }

        entry.At = now;
        _items.Add(entry);
        Trim(i => i.Kind == ClipKind.Image, ImageLimit);
        Trim(_ => true, Limit);
        return true;
    }

    public void Remove(ClipEntry entry) => _items.Remove(entry);

    public void Clear() => _items.RemoveAll(i => !i.Pinned);

    public string SavePinned() =>
        Secret.Protect(JsonSerializer.Serialize(_items.Where(i => i.Pinned && i.Kind is not (ClipKind.Image or ClipKind.Files)).OrderBy(i => i.At).Select(i => i.Text)));

    public void LoadPinned(string cipher, DateTime now)
    {
        string[] texts;
        try { texts = JsonSerializer.Deserialize<string[]>(Secret.Unprotect(cipher.Trim())) ?? []; }
        catch (JsonException) { return; }
        foreach (var text in texts.TakeLast(Limit))
        {
            if (FromText(text) is not { } entry) continue;
            entry.Pinned = true;
            Add(entry, now);
        }
    }

    private void Trim(Func<ClipEntry, bool> which, int limit)
    {
        var old = _items.Where(i => !i.Pinned && which(i)).OrderByDescending(i => i.At).Skip(limit).ToHashSet();
        if (old.Count > 0) _items.RemoveAll(old.Contains);
    }

    [GeneratedRegex("^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$")]
    private static partial Regex ColorPattern();
}
