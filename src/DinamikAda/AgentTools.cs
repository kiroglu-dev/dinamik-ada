using System.Text.Json.Nodes;
using System.Windows.Media;
using DinamikAda.Core;

namespace DinamikAda;

/// <summary>Bağlı yapay zekânın adada yapabildikleri. Pano, dosya, takvim ve bildirim içeriği dışarı verilmez.</summary>
internal static class AgentTools
{
    private static int _messages;

    public static async Task<string> RunAsync(IslandController c, string client, string tool, JsonObject input, CancellationToken stop)
    {
        if (!c.Settings.AgentEnabled) throw new ToolException("AI access is turned off in the Dinamik Ada settings.");
        return tool switch
        {
            "show_message" => ShowMessage(c, client, input),
            "set_task" => SetTask(c, client, input),
            "ask_user" => await AskAsync(c, client, input, stop),
            "send_text" => SendText(c, client, input),
            "start_timer" => StartTimer(c, input),
            "stop_timer" => StopTimer(c),
            "media_control" => Media(c, input),
            _ => Status(c),
        };
    }

    private static string ShowMessage(IslandController c, string client, JsonObject input)
    {
        var kind = Text(input, "kind", 10) ?? "info";
        var (glyph, tint) = kind switch
        {
            "success" => ("\uE73E", IslandController.Green),
            "warning" => ("\uE7BA", IslandController.Orange),
            "error" => ("\uEA39", IslandController.Red),
            _ => ("\uE99A", IslandController.Blue),
        };
        Notify(c, client, Required(input, "title", 80), Text(input, "body", 300), glyph, tint, Number(input, "seconds") ?? 6);
        return "Shown.";
    }

    private static string SetTask(IslandController c, string client, JsonObject input)
    {
        var title = Required(input, "title", 80);
        var detail = Text(input, "detail", 200) ?? "";
        switch (Text(input, "status", 10) ?? "running")
        {
            case "running":
                var progress = Number(input, "progress") is { } percent ? Math.Clamp(percent, 0, 100) / 100 : (double?)null;
                c.SetTask(client, new AgentTask(client, title, detail, progress, DateTime.UtcNow));
                return "Updated.";
            case "done":
                c.SetTask(client, null);
                Notify(c, client, title, detail.Length > 0 ? detail : Loc.T("Tamamlandı", "Done"), "\uE73E", IslandController.Green, 6);
                return "Marked as done.";
            case "failed":
                c.SetTask(client, null);
                Notify(c, client, title, detail.Length > 0 ? detail : Loc.T("Başarısız oldu", "Failed"), "\uEA39", IslandController.Red, 8);
                return "Marked as failed.";
            default:
                throw new ToolException("status must be running, done or failed.");
        }
    }

    private static async Task<string> AskAsync(IslandController c, string client, JsonObject input, CancellationToken stop)
    {
        var text = AgentQuestion.Clean(McpServer.Text(input["question"]), "question", AgentQuestion.MaxText);
        if (text.Length == 0) throw new ToolException("question is required.");
        var detail = AgentQuestion.Clean(McpServer.Text(input["detail"]), "detail", AgentQuestion.MaxDetail);
        var custom = input["options"] is JsonArray list ? AgentQuestion.CleanOptions(list.Select(McpServer.Text)) : null;
        var wait = TimeSpan.FromSeconds(Math.Clamp(Number(input, "seconds") ?? 50, 10, 300));
        var question = new AgentQuestion(client, text, detail, custom ?? [Loc.T("Evet", "Yes"), Loc.T("Hayır", "No")], DateTime.UtcNow + wait);
        return await c.AskAsync(question, stop) switch
        {
            AskResult.Answered when question.Answer.Result is { } chosen =>
                "The user answered: " + (custom is not null ? custom[chosen] : chosen == 0 ? "yes" : "no"),
            AskResult.TimedOut => "No answer: the time ran out. This is not approval. Ask in the chat if you still need a decision.",
            _ => "No answer: the user closed the question. This is not approval.",
        };
    }

    private static string SendText(IslandController c, string client, JsonObject input)
    {
        if (!c.Settings.ClipboardEnabled) throw new ToolException("The clipboard list is turned off in the settings.");
        var text = Required(input, "text", ClipHistory.MaxText);
        c.Clipboard.AddText(text);
        c.Show(new Hud(HudKind.Notification, "agent-text", Loc.T($"{client} bir metin gönderdi", $"{client} sent text"))
        {
            Subtitle = ClipHistory.FromText(text)?.Preview,
            Glyph = "\uE8C8",
            Tint = IslandController.Blue,
            Duration = TimeSpan.FromSeconds(5),
            Click = () => c.OpenTab(UI.IslandTab.Clipboard),
        });
        return "Added to the clipboard list. The user can click it to copy.";
    }

    private static string StartTimer(IslandController c, JsonObject input)
    {
        if (Number(input, "minutes") is not ({ } minutes and > 0 and <= 720)) throw new ToolException("minutes must be between 0 and 720.");
        var replace = input["replace"] is JsonValue value && value.TryGetValue(out bool yes) && yes;
        if (c.Timer.IsActive && !replace) throw new ToolException($"A timer is already active ({c.Timer.Display}). Ask the user before replacing it.");
        c.Timer.StartCountdown(TimeSpan.FromMinutes(minutes));
        return "Started.";
    }

    private static string StopTimer(IslandController c)
    {
        if (!c.Timer.IsActive) return "No timer was active.";
        c.Timer.Stop();
        return "Stopped.";
    }

    private static string Media(IslandController c, JsonObject input)
    {
        if (c.Media.State is null) throw new ToolException("Nothing is playing.");
        switch (Text(input, "action", 20))
        {
            case "play_pause": c.Media.PlayPause(); break;
            case "next": c.Media.Next(); break;
            case "previous": c.Media.Previous(); break;
            default: throw new ToolException("action must be play_pause, next or previous.");
        }

        return "Sent.";
    }

    private static string Status(IslandController c)
    {
        var status = new JsonObject { ["time"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:sszzz") };
        if (c.Media.State is { } m) status["music"] = new JsonObject { ["title"] = m.Title, ["artist"] = m.Artist, ["playing"] = m.Playing };
        if (c.Timer.IsActive) status["timer"] = new JsonObject { ["mode"] = c.Timer.Mode.ToString(), ["display"] = c.Timer.Display, ["running"] = c.Timer.IsRunning };
        if (c.Power.HasBattery) status["battery"] = new JsonObject { ["percent"] = c.Power.Percent, ["plugged_in"] = c.Power.PluggedIn };
        return status.ToJsonString(McpServer.Json);
    }

    private static void Notify(IslandController c, string client, string title, string? body, string glyph, Color tint, double seconds) =>
        c.Show(new Hud(HudKind.Notification, "agent:" + ++_messages, title)
        {
            Subtitle = body, Trailing = client, Glyph = glyph, Tint = tint, Duration = TimeSpan.FromSeconds(Math.Clamp(seconds, 2, 20)),
        });

    private static string Required(JsonObject input, string key, int max) =>
        Text(input, key, max) ?? throw new ToolException(key + " is required.");

    private static string? Text(JsonObject input, string key, int max)
    {
        if (McpServer.Text(input[key]) is not { } text || string.IsNullOrWhiteSpace(text)) return null;
        return text.Length > max ? text[..max] : text;
    }

    private static double? Number(JsonObject input, string key) =>
        input[key] is JsonValue value && value.TryGetValue(out double number) && double.IsFinite(number) ? number : null;
}
