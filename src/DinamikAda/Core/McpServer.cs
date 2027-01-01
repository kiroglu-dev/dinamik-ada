using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DinamikAda.Core;

/// <summary>Yapay zekâya gösterilecek, düzeltilebilir bir girdi hatası.</summary>
public sealed class ToolException(string message) : Exception(message);

/// <param name="Schema">Girdinin JSON şeması.</param>
public sealed record ServerTool(string Name, string Title, string Description, string Schema, bool ReadOnly);

/// <summary>
/// Adanın MCP sunucusu. Yalnızca ileti çözer; aracı kimin çalıştıracağını bilmez, bu yüzden hem köprüde hem testte kullanılır.
/// </summary>
public sealed class McpServer(Func<string, JsonObject, CancellationToken, Task<string>> run)
{
    private const string Instructions =
        "Dinamik Ada is a small always-visible island at the top of the user's Windows screen. "
        + "Use set_task to show live progress of long work and mark it done or failed at the end. "
        + "Use ask_user for a short decision you need from the user; no answer never means yes. "
        + "Use show_message only for things worth interrupting the user for. Keep texts short and in the user's language.";

    // ASCII dışı harfler okunur kalsın; çıktı HTML'e gömülmez.
    internal static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static IReadOnlyList<ServerTool> Tools { get; } =
    [
        new("show_message", "Show a message", "Shows a short message in the island for a few seconds.",
            """{"type":"object","properties":{"title":{"type":"string","description":"Short title, up to about 40 characters"},"body":{"type":"string","description":"Optional details, up to about 120 characters"},"kind":{"type":"string","enum":["info","success","warning","error"]},"seconds":{"type":"number","minimum":2,"maximum":20}},"required":["title"]}""", false),
        new("set_task", "Show task progress", "Shows or updates one live task in the island. Call again with the same or a new title to update it. Finish with status done or failed.",
            """{"type":"object","properties":{"title":{"type":"string","description":"What is being done, up to about 30 characters"},"detail":{"type":"string","description":"Current step"},"progress":{"type":"number","minimum":0,"maximum":100,"description":"Percent, omit when unknown"},"status":{"type":"string","enum":["running","done","failed"]}},"required":["title"]}""", false),
        new("ask_user", "Ask the user", "Shows a question with buttons in the island and waits for the user's choice. Only an explicit answer counts: if the user does not answer or closes it, do not proceed as if they agreed. Put everything the user needs to decide in the question and detail. This does not replace your app's own permission prompts.",
            """{"type":"object","properties":{"question":{"type":"string","maxLength":200,"description":"The full question"},"detail":{"type":"string","maxLength":300,"description":"What exactly will happen"},"options":{"type":"array","items":{"type":"string","maxLength":24},"minItems":2,"maxItems":3,"description":"Button texts, in the user's language. Omit for yes and no"},"seconds":{"type":"number","minimum":10,"maximum":300,"description":"How long to wait, 50 by default. Keep it below your tool timeout"}},"required":["question"]}""", false),
        new("send_text", "Send text to the clipboard list", "Puts text in the island's clipboard list. The user's clipboard is not changed until they click it.",
            """{"type":"object","properties":{"text":{"type":"string"}},"required":["text"]}""", false),
        new("start_timer", "Start a countdown", "Starts a countdown in the island. Fails if a timer is already active unless replace is true.",
            """{"type":"object","properties":{"minutes":{"type":"number","exclusiveMinimum":0,"maximum":720},"replace":{"type":"boolean"}},"required":["minutes"]}""", false),
        new("stop_timer", "Stop the timer", "Stops the active timer.", """{"type":"object","properties":{}}""", false),
        new("media_control", "Control music", "Controls the music that is playing.",
            """{"type":"object","properties":{"action":{"type":"string","enum":["play_pause","next","previous"]}},"required":["action"]}""", false),
        new("get_status", "Get island status", "Returns the local time, playing track, timer and battery. Does not return clipboard, files, calendar or notifications.",
            """{"type":"object","properties":{}}""", true),
    ];

    /// <summary>Tek satırlık iletiyi işler. Bildirimlere yanıt verilmez, null döner.</summary>
    public async Task<string?> HandleAsync(string line, CancellationToken stop = default)
    {
        JsonObject? message;
        try { message = JsonNode.Parse(line) as JsonObject; }
        catch (JsonException) { return Error(null, -32700, "Parse error"); }
        if (message is null) return Error(null, -32600, "Invalid request");
        if (message["id"] is not { } id) return null;
        if (Text(message["method"]) is not { } method) return Error(id, -32600, "Invalid request");

        var parameters = message["params"] as JsonObject ?? [];
        var requested = Text((parameters["_meta"] as JsonObject)?[Mcp.VersionKey]);
        var modern = requested is not null;
        if (modern && requested != Mcp.Modern)
        {
            return Error(id, -32022, "Unsupported protocol version",
                new JsonObject { ["supported"] = new JsonArray(Mcp.Modern, Mcp.Legacy), ["requested"] = requested });
        }

        try
        {
            return method switch
            {
                "initialize" => Reply(id, new JsonObject
                {
                    ["protocolVersion"] = Negotiate(Text(parameters["protocolVersion"])),
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = ServerInfo(),
                    ["instructions"] = Instructions,
                }, false),
                "server/discover" => Reply(id, Cacheable(new JsonObject
                {
                    ["supportedVersions"] = new JsonArray(Mcp.Modern),
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["instructions"] = Instructions,
                }), true),
                "ping" => Reply(id, [], modern),
                "tools/list" => Reply(id, modern ? Cacheable(ToolList()) : ToolList(), modern),
                "tools/call" => await CallAsync(id, parameters, modern, stop),
                _ => Error(id, -32601, "Method not found"),
            };
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Log.Error("MCP isteği", e);
            return Error(id, -32603, "Internal error");
        }
    }

    public static string Failure(JsonNode id, string text, bool modern) => Reply(id, new JsonObject
    {
        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
        ["isError"] = true,
    }, modern);

    private async Task<string> CallAsync(JsonNode id, JsonObject parameters, bool modern, CancellationToken stop)
    {
        var name = Text(parameters["name"]);
        if (Tools.All(t => t.Name != name)) return Error(id, -32602, "Unknown tool");
        try
        {
            var text = await run(name!, parameters["arguments"] as JsonObject ?? [], stop);
            return Reply(id, new JsonObject { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }) }, modern);
        }
        catch (ToolException e)
        {
            return Failure(id, e.Message, modern);
        }
    }

    /// <summary>Eski istemcinin sürümü biliniyorsa onunla konuşulur, bilinmiyorsa en yenisi önerilir.</summary>
    private static string Negotiate(string? version) =>
        version is "2024-11-05" or "2025-03-26" or "2025-06-18" ? version : Mcp.Legacy;

    private static JsonObject ToolList() => new()
    {
        ["tools"] = new JsonArray([.. Tools.Select(t => new JsonObject
        {
            ["name"] = t.Name,
            ["title"] = t.Title,
            ["description"] = t.Description,
            ["inputSchema"] = JsonNode.Parse(t.Schema),
            ["annotations"] = new JsonObject { ["readOnlyHint"] = t.ReadOnly, ["destructiveHint"] = false, ["openWorldHint"] = false },
        })]),
    };

    private static JsonObject Cacheable(JsonObject result)
    {
        result["ttlMs"] = 3600000;
        result["cacheScope"] = "public";
        return result;
    }

    private static JsonObject ServerInfo() => new() { ["name"] = "dinamik-ada", ["title"] = "Dinamik Ada", ["version"] = Mcp.AppVersion };

    private static string Reply(JsonNode id, JsonObject result, bool modern)
    {
        if (modern)
        {
            result["resultType"] = "complete";
            result["_meta"] = new JsonObject { [Mcp.ServerKey] = ServerInfo() };
        }

        return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["result"] = result }.ToJsonString(Json);
    }

    private static string Error(JsonNode? id, int code, string message, JsonObject? data = null)
    {
        var error = new JsonObject { ["code"] = code, ["message"] = message };
        if (data is not null) error["data"] = data;
        return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["error"] = error }.ToJsonString(Json);
    }

    internal static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;
}

/// <summary>Bir yapay zekânın adada gösterdiği sürmekte olan iş.</summary>
public sealed record AgentTask(string Client, string Title, string Detail, double? Progress, DateTime At)
{
    /// <summary>Haber kesilirse iş ekranda sonsuza kadar kalmasın.</summary>
    public static readonly TimeSpan Expiry = TimeSpan.FromMinutes(10);

    public static string ClientName(string raw) => raw.ToLowerInvariant() switch
    {
        var n when n.Contains("claude") => "Claude",
        var n when n.Contains("codex") || n.Contains("chatgpt") || n.Contains("openai") => "ChatGPT",
        "" => "MCP",
        _ => raw.Length > 24 ? raw[..24] : raw,
    };
}
