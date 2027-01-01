using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DinamikAda.Core;

/// <param name="Calendar">Araç takvim okuyabiliyorsa onu çağıracak girdiler.</param>
public sealed record McpTool(string Name, string Title, string Description, bool ReadOnly, bool NeedsInput, JsonObject? Calendar = null);

/// <summary>Kullanıcıya gösterilebilir bağlantı hatası. Adres veya anahtar içermez.</summary>
public sealed class McpException(string message) : Exception(message);

internal static class Mcp
{
    /// <summary>El sıkışması olmayan, her istekte sürüm taşıyan yeni kuşak.</summary>
    public const string Modern = "2026-07-28";

    /// <summary>"initialize" ile oturum açan önceki kuşak.</summary>
    public const string Legacy = "2025-11-25";

    public const string VersionKey = "io.modelcontextprotocol/protocolVersion";
    public const string ClientKey = "io.modelcontextprotocol/clientInfo";
    public const string CapabilitiesKey = "io.modelcontextprotocol/clientCapabilities";
    public const string ServerKey = "io.modelcontextprotocol/serverInfo";

    public static string AppVersion => typeof(Mcp).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
}

/// <summary>Uzak bir MCP sunucusunun araçlarını okuyan küçük istemci (Streamable HTTP, iki protokol kuşağı).</summary>
public sealed class McpClient : IDisposable
{
    private const long MaxBytes = 4 * 1024 * 1024;
    private const int MaxPages = 10;
    private readonly HttpClient _http;
    private readonly Uri _address;
    private readonly string _token;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _session;
    private string _version = Mcp.Modern;
    private bool _ready;
    private int _id;

    public McpClient(Uri address, string token, HttpMessageHandler? handler = null)
    {
        (_address, _token) = (address, token);
        // Yönlendirme izlenmez: anahtar başka bir adrese taşınmasın.
        _http = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(30),
            MaxResponseContentBufferSize = MaxBytes,
        };
    }

    /// <summary>Yalnızca https kabul edilir; http sadece bu bilgisayardaki sunucular içindir.</summary>
    public static Uri? ParseAddress(string text) =>
        Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)) ? uri : null;

    public void Dispose() => _http.Dispose();

    public async Task<IReadOnlyList<McpTool>> ListToolsAsync()
    {
        var tools = new List<McpTool>();
        string? cursor = null;
        for (var page = 0; page < MaxPages; page++)
        {
            var result = await RequestAsync("tools/list", cursor is null ? [] : new JsonObject { ["cursor"] = cursor });
            foreach (var tool in result["tools"] as JsonArray ?? [])
                if (ReadTool(tool) is { } info) tools.Add(info);
            cursor = Text(result["nextCursor"]);
            if (string.IsNullOrEmpty(cursor)) break;
        }

        return tools;
    }

    /// <summary>Aracı çalıştırır, sonucun metnini döner.</summary>
    public async Task<string> CallAsync(string tool, JsonObject? input = null)
    {
        var result = await RequestAsync("tools/call", new JsonObject { ["name"] = tool, ["arguments"] = input?.DeepClone() ?? new JsonObject() });
        var text = string.Join("\n", (result["content"] as JsonArray ?? [])
            .Where(c => Text(c?["type"]) == "text").Select(c => Text(c!["text"]) ?? ""));
        if (text.Length == 0 && result["structuredContent"] is { } data) text = data.ToJsonString();
        if (result["isError"] is JsonValue error && error.TryGetValue(out bool failed) && failed)
            throw new McpException(text.Length is > 0 and < 200 ? text : Loc.T("Araç hata döndürdü.", "The tool returned an error."));
        return text;
    }

    private async Task<JsonObject> RequestAsync(string method, JsonObject parameters)
    {
        await _gate.WaitAsync();
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                if (!_ready) await OpenAsync();
                var (status, reply) = await SendAsync(method, (JsonObject)parameters.DeepClone());
                // Eski kuşakta oturum süresi dolunca 404 gelir; bir kez yeniden bağlan.
                if (status == HttpStatusCode.NotFound && _session is not null && attempt == 0)
                {
                    _ready = false;
                    continue;
                }

                return Result(status, reply);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task OpenAsync()
    {
        (_version, _session) = (Mcp.Modern, null);
        var (_, reply) = await SendAsync("server/discover", []);
        if (reply?["result"] is JsonObject found)
        {
            if (found["supportedVersions"] is JsonArray versions && !versions.Any(v => Text(v) == Mcp.Modern))
                throw new McpException(Loc.T("Sunucunun MCP sürümü desteklenmiyor.", "The server's MCP version isn't supported."));
            _ready = true;
            return;
        }

        _version = Mcp.Legacy;
        var (status, hello) = await SendAsync("initialize", new JsonObject
        {
            ["protocolVersion"] = Mcp.Legacy,
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = ClientInfo(),
        });
        _version = Text(Result(status, hello)["protocolVersion"]) ?? Mcp.Legacy;
        await SendAsync("notifications/initialized", null);
        _ready = true;
    }

    private static JsonObject ClientInfo() => new() { ["name"] = "dinamik-ada", ["version"] = Mcp.AppVersion };

    /// <param name="parameters">Boşsa yanıt beklenmeyen bir bildirim gönderilir.</param>
    private async Task<(HttpStatusCode Status, JsonObject? Reply)> SendAsync(string method, JsonObject? parameters)
    {
        var message = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method };
        var id = 0;
        if (parameters is not null)
        {
            message["id"] = id = ++_id;
            if (_version == Mcp.Modern)
            {
                parameters["_meta"] = new JsonObject
                {
                    [Mcp.VersionKey] = Mcp.Modern,
                    [Mcp.ClientKey] = ClientInfo(),
                    [Mcp.CapabilitiesKey] = new JsonObject(),
                };
            }

            message["params"] = parameters;
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, _address)
        {
            Content = new StringContent(message.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        if (method != "initialize") request.Headers.TryAddWithoutValidation("MCP-Protocol-Version", _version);
        if (_version == Mcp.Modern)
        {
            request.Headers.TryAddWithoutValidation("Mcp-Method", method);
            if (method == "tools/call") request.Headers.TryAddWithoutValidation("Mcp-Name", HeaderValue(Text(parameters!["name"])!));
        }

        if (_session is not null) request.Headers.TryAddWithoutValidation("Mcp-Session-Id", _session);
        if (_token.Length > 0) request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + _token);

        try
        {
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new McpException(Loc.T("Sunucu anahtarı kabul etmedi.", "The server rejected the key."));
            if ((int)response.StatusCode is >= 300 and < 400)
                throw new McpException(Loc.T("Bu adres bir MCP sunucusu değil, başka bir sayfaya yönlendiriyor.", "This address isn't an MCP server; it redirects to another page."));
            if (response.Headers.TryGetValues("Mcp-Session-Id", out var sessions)) _session = sessions.FirstOrDefault();
            if (parameters is null) return (response.StatusCode, null);

            await using var body = await response.Content.ReadAsStreamAsync();
            using var limit = new CancellationTokenSource(_http.Timeout);
            var reply = response.Content.Headers.ContentType?.MediaType == "text/event-stream"
                ? await ReadEventsAsync(body, id, limit.Token)
                : Parse(await ReadAllAsync(body, limit.Token));
            return (response.StatusCode, reply);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or ObjectDisposedException)
        {
            throw new McpException(Loc.T("Sunucuya ulaşılamadı.", "Couldn't reach the server."));
        }
        catch (OperationCanceledException)
        {
            throw new McpException(Loc.T("Sunucu zamanında yanıt vermedi.", "The server took too long to respond."));
        }
    }

    private static async Task<string> ReadAllAsync(Stream body, CancellationToken stop)
    {
        using var memory = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int read;
        while ((read = await body.ReadAsync(buffer, stop)) > 0)
        {
            if (memory.Length + read > MaxBytes) throw new IOException();
            memory.Write(buffer, 0, read);
        }

        return Encoding.UTF8.GetString(memory.GetBuffer(), 0, (int)memory.Length);
    }

    /// <summary>Olay akışından kendi isteğimizin yanıtını bulur, aradaki bildirimleri atlar.</summary>
    private static async Task<JsonObject?> ReadEventsAsync(Stream body, int id, CancellationToken stop)
    {
        using var reader = new StreamReader(body, Encoding.UTF8);
        var data = new StringBuilder();
        long total = 0;
        while (true)
        {
            var line = await reader.ReadLineAsync(stop);
            total += line?.Length ?? 0;
            if (total > MaxBytes) throw new IOException();
            if (line is { Length: > 0 })
            {
                if (line.StartsWith("data:", StringComparison.Ordinal)) data.Append(line.AsSpan(5).TrimStart(' ')).Append('\n');
                continue;
            }

            if (data.Length > 0 && Parse(data.ToString()) is { } message && message["id"] is JsonValue value
                && value.TryGetValue(out int got) && got == id) return message;
            data.Clear();
            if (line is null) return null;
        }
    }

    private static JsonObject? Parse(string text)
    {
        try { return JsonNode.Parse(text) as JsonObject; }
        catch (JsonException) { return null; }
    }

    private static JsonObject Result(HttpStatusCode status, JsonObject? reply)
    {
        if (reply?["result"] is JsonObject result) return result;
        if (Text(reply?["error"]?["message"]) is { Length: > 0 and < 200 } message) throw new McpException(message);
        throw new McpException(Loc.T($"Sunucu beklenmeyen bir yanıt verdi ({(int)status}).", $"The server gave an unexpected response ({(int)status})."));
    }

    private static McpTool? ReadTool(JsonNode? node)
    {
        if (node is not JsonObject tool || Text(tool["name"]) is not { Length: > 0 } name) return null;
        var notes = tool["annotations"] as JsonObject;
        var title = Text(tool["title"]) ?? Text(notes?["title"]) ?? McpText.Humanize(name);
        var readOnly = notes?["readOnlyHint"] is JsonValue hint && hint.TryGetValue(out bool value) ? value : LooksReadOnly(name);
        var needs = tool["inputSchema"]?["required"] is JsonArray { Count: > 0 };
        return new McpTool(name, title, Text(tool["description"]) ?? "", readOnly, needs, McpCalendar.Arguments(name, tool["inputSchema"] as JsonObject));
    }

    /// <summary>Sunucu belirtmemişse yalnızca adı açıkça okuma olan araçlar güvenli sayılır.</summary>
    private static bool LooksReadOnly(string name) =>
        new[] { "get", "list", "read", "search", "describe", "show", "find" }.Any(p =>
            name.StartsWith(p + "_", StringComparison.OrdinalIgnoreCase) || name.StartsWith(p + "-", StringComparison.OrdinalIgnoreCase))
        || name.EndsWith("_overview", StringComparison.OrdinalIgnoreCase) || name.EndsWith("_status", StringComparison.OrdinalIgnoreCase);

    private static string HeaderValue(string name) => name.All(c => c is > ' ' and < (char)127)
        ? name
        : $"=?base64?{Convert.ToBase64String(Encoding.UTF8.GetBytes(name))}?=";

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;
}

/// <summary>Araç sonuçlarını insanın okuyacağı satırlara çevirir.</summary>
public static class McpText
{
    private const int MaxLines = 200;

    public static string Humanize(string name)
    {
        var words = new StringBuilder();
        foreach (var c in name)
        {
            if (c is '_' or '-' or '.') words.Append(' ');
            else if (char.IsUpper(c) && words.Length > 0 && char.IsLower(words[^1])) words.Append(' ').Append(char.ToLowerInvariant(c));
            else words.Append(c);
        }

        var text = words.ToString().Trim();
        return text.Length == 0 ? name : char.ToUpperInvariant(text[0]) + text[1..];
    }

    /// <summary>JSON ise önce tekil değerler, sonra listeler; değilse metnin kendi satırları.</summary>
    public static List<string> Lines(string text)
    {
        JsonNode? node = null;
        if (text.AsSpan().TrimStart() is ['{' or '[', ..])
        {
            try { node = JsonNode.Parse(text); }
            catch (JsonException) { /* Düz metin olarak gösterilir. */ }
        }

        if (node is null) return [.. text.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(MaxLines)];
        var lines = new List<string>();
        Add(lines, node, "");
        return lines.Count > MaxLines ? lines[..MaxLines] : lines;
    }

    /// <summary>İki sonuç arasındaki ilk anlamlı farkı döner. Yalnızca tarih değiştiyse fark sayılmaz.</summary>
    public static string? FirstChange(IReadOnlyList<string> before, IReadOnlyList<string> after)
    {
        var old = before.ToHashSet();
        return after.FirstOrDefault(l => !old.Contains(l) && !IsDate(l)) ?? (after.Count < before.Count ? Loc.T("Kayıt sayısı azaldı", "Fewer items than before") : null);
    }

    private static bool IsDate(string line)
    {
        var at = line.IndexOf(": ", StringComparison.Ordinal);
        var value = at < 0 ? line : line[(at + 2)..];
        return value.Length >= 8 && !value.Contains(Separator)
            && DateTime.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out _);
    }

    private const string Separator = "  ·  ";

    private static void Add(List<string> lines, JsonNode node, string label)
    {
        if (lines.Count > MaxLines) return;
        switch (node)
        {
            case JsonObject map:
                foreach (var (key, value) in map)
                    if (Plain(value) is { Length: > 0 } text) lines.Add($"{Humanize(key)}: {text}");
                foreach (var (key, value) in map)
                    if (value is JsonObject or JsonArray { Count: > 0 }) Add(lines, value, Humanize(key));
                break;
            case JsonArray list:
                if (label.Length > 0) lines.Add(label + ":");
                foreach (var item in list)
                {
                    if (item is JsonObject row)
                    {
                        var cells = row.Select(c => Plain(c.Value)).Where(c => !string.IsNullOrEmpty(c)).Take(5);
                        lines.Add("• " + string.Join(Separator, cells));
                    }
                    else if (Plain(item) is { Length: > 0 } text)
                    {
                        lines.Add("• " + text);
                    }
                }

                break;
            default:
                if (Plain(node) is { Length: > 0 } plain) lines.Add(plain);
                break;
        }
    }

    private static string? Plain(JsonNode? node) => node is JsonValue value
        ? (value.TryGetValue(out string? s) ? s : value.ToJsonString()).ReplaceLineEndings(" ").Trim()
        : null;
}
