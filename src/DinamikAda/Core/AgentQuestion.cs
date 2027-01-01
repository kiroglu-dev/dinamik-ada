using System.Globalization;
using System.Text;

namespace DinamikAda.Core;

/// <summary>Bir yapay zekânın kullanıcıya sorduğu, adada düğmelerle yanıtlanan soru.</summary>
public sealed class AgentQuestion(string client, string text, string detail, IReadOnlyList<string> options, DateTime deadline)
{
    public const int MaxText = 200, MaxDetail = 300, MaxOption = 24, MaxOptions = 3;
    private readonly TaskCompletionSource<int?> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string Client { get; } = client;
    public string Text { get; } = text;
    public string Detail { get; } = detail;
    public IReadOnlyList<string> Options { get; } = options;
    public DateTime Deadline { get; } = deadline;

    /// <summary>Seçilen düğmenin sırası; kullanıcı soruyu yanıtlamadan kapattıysa null.</summary>
    public Task<int?> Answer => _answer.Task;

    public void Choose(int? option) => _answer.TrySetResult(option is >= 0 && option < Options.Count ? option : null);

    /// <summary>
    /// Metni tek satıra indirir, görünmeyen karakterleri atar. Sığmayan metin kırpılmaz, reddedilir:
    /// kullanıcı tamamını görmediği bir şeyi onaylamamalı.
    /// </summary>
    public static string Clean(string? raw, string field, int max)
    {
        var clean = new StringBuilder();
        foreach (var c in raw ?? "")
        {
            if (char.IsWhiteSpace(c)) clean.Append(' ');
            else if (char.GetUnicodeCategory(c) is not (UnicodeCategory.Control or UnicodeCategory.Format)) clean.Append(c);
        }

        var text = string.Join(' ', clean.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return text.Length <= max ? text : throw new ToolException($"{field} is too long ({text.Length} characters, the limit is {max}). Shorten it so the user can read all of it.");
    }

    public static IReadOnlyList<string> CleanOptions(IEnumerable<string?> raw)
    {
        var options = raw.Select(o => Clean(o, "option", MaxOption)).ToList();
        if (options.Count is < 2 or > MaxOptions || options.Any(o => o.Length == 0)
            || options.Distinct(StringComparer.CurrentCultureIgnoreCase).Count() != options.Count)
            throw new ToolException($"options must be 2 to {MaxOptions} different, non-empty texts.");
        return options;
    }
}
