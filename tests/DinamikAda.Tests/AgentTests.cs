using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using DinamikAda.Core;
using DinamikAda.Services;

namespace DinamikAda.Tests;

public class McpServerTests
{
    private static readonly McpServer Server = new((tool, input, _) => tool == "stop_timer" ? throw new ToolException("olmadı") : Task.FromResult($"{tool} {input["title"]}"));
    private static async Task<JsonNode> Ask(string json) => JsonNode.Parse((await Server.HandleAsync(json))!)!;

    [Fact]
    public async Task Older_clients_shake_hands_first()
    {
        var hello = await Ask("""{"jsonrpc":"2.0","id":0,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"claude-ai","version":"1"}}}""");
        Assert.Equal(0, (int)hello["id"]!);
        Assert.Equal("2025-06-18", (string?)hello["result"]!["protocolVersion"]);
        Assert.Null(await Server.HandleAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""));
        var tools = await Ask("""{"jsonrpc":"2.0","id":"a","method":"tools/list"}""");
        Assert.Equal(McpServer.Tools.Count, tools["result"]!["tools"]!.AsArray().Count);
        Assert.Null(tools["result"]!["resultType"]);
        Assert.Equal("2025-11-25", (string?)(await Ask("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2099-01-01"}}"""))["result"]!["protocolVersion"]);
    }

    [Fact]
    public async Task Newer_clients_skip_the_handshake()
    {
        const string meta = "\"_meta\":{\"io.modelcontextprotocol/protocolVersion\":\"2026-07-28\"}";
        var found = (await Ask("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"server/discover\",\"params\":{" + meta + "}}"))["result"]!;
        Assert.Equal("2026-07-28", (string?)found["supportedVersions"]![0]);
        Assert.Equal("complete", (string?)found["resultType"]);
        var list = (await Ask("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\",\"params\":{" + meta + "}}"))["result"]!;
        Assert.NotNull(list["ttlMs"]);
        var wrong = await Ask("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/list\",\"params\":{\"_meta\":{\"io.modelcontextprotocol/protocolVersion\":\"1900-01-01\"}}}");
        Assert.Equal(-32022, (int)wrong["error"]!["code"]!);
    }

    [Fact]
    public async Task Runs_tools_and_reports_failures_to_the_model()
    {
        var ok = await Ask("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"show_message","arguments":{"title":"çğış"}}}""");
        Assert.Contains("çğış", (string?)ok["result"]!["content"]![0]!["text"]);
        var failed = await Ask("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"stop_timer"}}""");
        Assert.True((bool)failed["result"]!["isError"]!);
        Assert.Equal(-32602, (int)(await Ask("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"format_disk"}}"""))["error"]!["code"]!);
    }

    [Theory]
    [InlineData("{ bozuk", -32700)]
    [InlineData("[]", -32600)]
    [InlineData("""{"id":1}""", -32600)]
    [InlineData("""{"id":1,"method":"yok"}""", -32601)]
    public async Task Garbage_gets_an_error_not_a_crash(string line, int code) => Assert.Equal(code, (int)(await Ask(line))["error"]!["code"]!);

    [Fact]
    public void Bridge_answers_listing_itself_and_explains_when_the_island_is_closed()
    {
        AgentBridge.PipeName = "ada-test-" + Guid.NewGuid().ToString("N");
        using var input = new MemoryStream(Encoding.UTF8.GetBytes("""
            {"jsonrpc":"2.0","id":1,"method":"tools/list"}

            {"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"get_status"}}
            """));
        using var output = new MemoryStream();
        AgentBridge.RunStdio(input, output);
        var lines = Encoding.UTF8.GetString(output.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("{", lines[0]);
        Assert.Contains("not running", lines[1]);
    }
}

public class McpClientTests
{
    /// <summary>Gerçek ağa çıkmadan sunucu gibi davranır.</summary>
    private sealed class Fake(Func<HttpRequestMessage, JsonNode, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Methods { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(stop))!;
            Methods.Add((string)body["method"]!);
            return answer(request, body);
        }
    }

    private static HttpResponseMessage Json(JsonNode body, string result, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent($$"""{"jsonrpc":"2.0","id":{{body["id"]}},"result":{{result}}}""", Encoding.UTF8, "application/json") };

    private static readonly Uri Address = new("https://example.com/mcp");

    private const string ToolJson = """
        {"tools":[{"name":"panel_overview","inputSchema":{"type":"object"}},
        {"name":"list_records","inputSchema":{"type":"object","required":["kind"]}},
        {"name":"delete_all","inputSchema":{"type":"object"}},
        {"name":"get_and_erase","annotations":{"readOnlyHint":false},"inputSchema":{"type":"object"}}]}
        """;

    [Fact]
    public async Task Falls_back_to_the_older_handshake_and_reads_event_streams()
    {
        var fake = new Fake((request, body) =>
        {
            switch ((string)body["method"]!)
            {
                case "server/discover":
                    return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("") };
                case "initialize":
                    var hello = Json(body, """{"protocolVersion":"2025-06-18"}""");
                    hello.Headers.Add("Mcp-Session-Id", "s1");
                    return hello;
                case "notifications/initialized":
                    return new HttpResponseMessage(HttpStatusCode.Accepted);
                default:
                    Assert.Equal("s1", request.Headers.GetValues("Mcp-Session-Id").Single());
                    Assert.Equal("2025-06-18", request.Headers.GetValues("MCP-Protocol-Version").Single());
                    var events = ": merhaba\n\ndata: {\"jsonrpc\":\"2.0\",\"method\":\"notifications/progress\"}\n\nevent: message\ndata: {\"jsonrpc\":\"2.0\",\"id\":"
                                 + body["id"] + ",\"result\":" + ToolJson.ReplaceLineEndings("") + "}\n\n";
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(events, Encoding.UTF8, "text/event-stream") };
            }
        });
        using var client = new McpClient(Address, "", fake);
        var tools = await client.ListToolsAsync();
        Assert.Equal(4, tools.Count);
        // Yalnızca okuyan ve girdi istemeyen tek araç budur.
        Assert.Equal("panel_overview", Assert.Single(tools, t => t is { ReadOnly: true, NeedsInput: false }).Name);
        Assert.Equal(["server/discover", "initialize", "notifications/initialized", "tools/list"], fake.Methods);
    }

    [Fact]
    public async Task Talks_to_newer_servers_without_a_session()
    {
        var fake = new Fake((request, body) =>
        {
            Assert.Equal("2026-07-28", (string?)body["params"]!["_meta"]!["io.modelcontextprotocol/protocolVersion"]);
            Assert.Equal((string)body["method"]!, request.Headers.GetValues("Mcp-Method").Single());
            Assert.Equal("Bearer gizli", request.Headers.GetValues("Authorization").Single());
            return (string)body["method"]! == "server/discover"
                ? Json(body, """{"supportedVersions":["2026-07-28"]}""")
                : Json(body, """{"content":[{"type":"text","text":"tamam"}]}""");
        });
        using var client = new McpClient(Address, "gizli", fake);
        Assert.Equal("tamam", await client.CallAsync("panel_overview"));
        Assert.Equal(["server/discover", "tools/call"], fake.Methods);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TemporaryRedirect)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Bad_answers_become_readable_errors(HttpStatusCode status)
    {
        using var client = new McpClient(Address, "", new Fake((_, _) => new HttpResponseMessage(status) { Content = new StringContent("<html>") }));
        await Assert.ThrowsAsync<McpException>(client.ListToolsAsync);
    }

    [Theory]
    [InlineData("https://example.com/mcp/anahtar", true)]
    [InlineData("http://localhost:3000/mcp", true)]
    [InlineData("http://example.com/mcp", false)]
    [InlineData("file:///c:/x", false)]
    [InlineData("merhaba", false)]
    public void Only_safe_addresses_are_accepted(string text, bool ok) => Assert.Equal(ok, McpClient.ParseAddress(text) is not null);

    [Fact]
    public void Results_become_lines_and_date_changes_are_not_news()
    {
        var before = McpText.Lines("""{"today":"2027-01-01","pages":[{"kind":"task","records":4}],"pendingApprovals":1}""");
        Assert.Equal(["Today: 2027-01-01", "Pending approvals: 1", "Pages:", "• task  ·  4"], before);
        Assert.Null(McpText.FirstChange(before, McpText.Lines("""{"today":"2027-01-02","pages":[{"kind":"task","records":4}],"pendingApprovals":1}""")));
        Assert.Equal("Pending approvals: 2", McpText.FirstChange(before, McpText.Lines("""{"today":"2027-01-02","pages":[{"kind":"task","records":4}],"pendingApprovals":2}""")));
        Assert.Equal(["{ düz", "metin"], McpText.Lines("{ düz\r\n\r\n  metin"));
    }
}

public class AgentSetupTests
{
    private const string Exe = @"C:\Program Files\Ada\DinamikAda.exe";

    [Fact]
    public void Json_edit_keeps_everything_else()
    {
        var text = AgentSetup.AddJson("""{"tema":"koyu","mcpServers":{"başka":{"command":"x"}}}""", Exe);
        var root = JsonNode.Parse(text)!;
        Assert.Equal(Exe, (string?)root["mcpServers"]!["dinamik-ada"]!["command"]);
        Assert.Equal("x", (string?)root["mcpServers"]!["başka"]!["command"]);
        Assert.Contains("koyu", text);
        Assert.DoesNotContain("dinamik-ada", AgentSetup.RemoveJson(text));
        Assert.NotNull(JsonNode.Parse(AgentSetup.AddJson("", Exe))!["mcpServers"]);
        Assert.ThrowsAny<Exception>(() => AgentSetup.AddJson("{ bozuk", Exe));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Toml_edit_is_repeatable_and_reversible(string line)
    {
        var original = string.Join(line, "model = \"x\"", "", "[mcp_servers.diger]", "command = \"y\"", "", "[projects.'c:\\a']", "trust_level = \"trusted\"", "");
        var once = AgentSetup.AddToml(original, Exe);
        Assert.Contains("command = \"C:\\\\Program Files\\\\Ada\\\\DinamikAda.exe\"", once);
        Assert.Equal(once, AgentSetup.AddToml(once, Exe));
        Assert.Equal(original.TrimEnd(), AgentSetup.RemoveToml(once).TrimEnd());

        var middle = once + $"{line}[mcp_servers.dinamik-ada.env]{line}A = \"1\"{line}{line}[son]{line}b = 2{line}";
        var removed = AgentSetup.RemoveToml(middle);
        Assert.DoesNotContain("dinamik-ada", removed);
        Assert.Contains("[son]", removed);
        Assert.Contains("[mcp_servers.diger]", removed);
    }
}

public class ClipTests
{
    private static readonly DateTime T0 = new(2027, 1, 1, 12, 0, 0);

    [Theory]
    [InlineData("https://example.com/a?b=c", ClipKind.Link)]
    [InlineData("#FF7A59", ClipKind.Color)]
    [InlineData("#merhaba", ClipKind.Text)]
    [InlineData("bak: https://example.com", ClipKind.Text)]
    public void Recognizes_kinds(string text, ClipKind kind) => Assert.Equal(kind, ClipHistory.FromText(text)!.Kind);

    [Fact]
    public void Repeats_move_to_the_top_and_old_items_leave_but_pins_stay()
    {
        var clips = new ClipHistory();
        var pinned = ClipHistory.FromText("sabit")!;
        clips.Add(pinned, T0);
        pinned.Pinned = true;
        for (var i = 0; i < 100; i++) clips.Add(ClipHistory.FromText("m" + i)!, T0.AddSeconds(i + 1));
        Assert.Equal(ClipHistory.Limit + 1, clips.Count);
        Assert.False(clips.Add(ClipHistory.FromText("m70")!, T0.AddHours(1)));
        Assert.Equal(["sabit", "m70", "m99"], clips.Items.Take(3).Select(i => i.Text));
        clips.Clear();
        Assert.Same(pinned, Assert.Single(clips.Items));
        Assert.Null(ClipHistory.FromText("  \n "));
    }

    [Fact]
    public void Pins_are_encrypted_on_disk()
    {
        var clips = new ClipHistory();
        var pinned = ClipHistory.FromText("çok gizli not")!;
        pinned.Pinned = true;
        clips.Add(pinned, T0);
        clips.Add(ClipHistory.FromText("sabit değil")!, T0);
        var saved = clips.SavePinned();
        Assert.DoesNotContain("gizli", saved);
        var again = new ClipHistory();
        again.LoadPinned(saved, T0);
        Assert.Equal("çok gizli not", Assert.Single(again.Items).Text);
        again.LoadPinned("bozuk", T0);
    }

    [Fact]
    public void Password_manager_content_is_private()
    {
        var results = new List<bool>();
        var thread = new Thread(() =>
        {
            foreach (var (format, value) in new (string, object)[]
                     {
                         ("ExcludeClipboardContentFromMonitorProcessing", "1"), ("CanIncludeInClipboardHistory", new MemoryStream(new byte[4])),
                         ("CanIncludeInClipboardHistory", new MemoryStream([1, 0, 0, 0])), (DataFormats.UnicodeText, "merhaba"),
                     })
            {
                var data = new DataObject();
                data.SetData(format, value);
                results.Add(ClipboardService.IsPrivate(data));
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Equal([true, true, false, false], results);
    }
}

public class McpCalendarTests
{
    private static readonly DateTime From = new(2027, 1, 1), To = new(2027, 3, 1);
    private static List<CalendarEvent> Read(string rows) => McpCalendar.Read("{\"total\":1,\"records\":[" + rows + "]}", From, To).Events!;
    private static JsonObject? Arguments(string tool, string schema) => McpCalendar.Arguments(tool, JsonNode.Parse(schema) as JsonObject);

    [Fact]
    public void Finds_the_calendar_in_a_general_listing_tool()
    {
        var input = Arguments("list_records", """{"properties":{"kind":{"enum":["task","event","booking"]},"limit":{"type":"integer","maximum":100},"offset":{"type":"integer"},"query":{"type":"string"}},"required":["kind"]}""")!;
        Assert.Equal("""{"kind":"event","limit":100,"offset":0}""", input.ToJsonString());
        Assert.Null(McpCalendar.NextPage(input, 23));
        Assert.Equal(100, (int)McpCalendar.NextPage(input, 100)!["offset"]!);
    }

    [Theory]
    [InlineData("list_events", "{}", true)]
    [InlineData("get_calendar", "{}", true)]
    [InlineData("list_events", """{"required":["calendarId"]}""", false)]
    [InlineData("list_tasks", "{}", false)]
    [InlineData("prevent", "{}", false)]
    [InlineData("get_record", """{"properties":{"kind":{"enum":["event"]},"id":{}},"required":["kind","id"]}""", false)]
    [InlineData("list_records", """{"properties":{"kind":{"enum":["task"]}},"required":["kind"]}""", false)]
    public void Uses_a_tool_only_when_every_input_is_known(string tool, string schema, bool ok) => Assert.Equal(ok, Arguments(tool, schema) is not null);

    [Fact]
    public void Reads_separate_date_and_time_with_the_end_in_the_title()
    {
        var day = new DateTime(2027, 1, 5);
        var shift = Assert.Single(Read("""{"title":"Kurs 09.15 - 11.45","date":"2027-01-05","time":"09:15","client":"Ofis","status":"Planlandı"}"""));
        Assert.Equal(new CalendarEvent("Kurs 09.15 - 11.45", day.AddHours(9.25), day.AddHours(11.75), false, "Ofis"), shift);
        Assert.Equal(day.AddDays(1), Assert.Single(Read("""{"title":"Konser 21.00 - 00.00","date":"2027-01-05","time":"21:00"}""")).End);
        // Başlangıcı tutmayan aralık bitiş sayılmaz.
        var other = Assert.Single(Read("""{"title":"Rapor 08.00 - 16.00","date":"2027-01-05","time":"18:30"}"""));
        Assert.Equal(other.Start, other.End);
    }

    [Fact]
    public void Reads_all_day_and_full_timestamps()
    {
        var day = new DateTime(2027, 1, 5);
        Assert.Equal(new CalendarEvent("Tatil", day, day.AddDays(1), true, ""), Assert.Single(Read("""{"title":"Tatil","date":"2027-01-05","time":""}""")));
        var google = Assert.Single(Read("""{"summary":"Toplantı","start":{"dateTime":"2027-01-05T10:00:00Z"},"end":{"dateTime":"2027-01-05T11:00:00Z"}}"""));
        Assert.Equal(new DateTime(2027, 1, 5, 10, 0, 0, DateTimeKind.Utc).ToLocalTime(), google.Start);
        Assert.Equal(TimeSpan.FromHours(1), google.End - google.Start);
    }

    [Fact]
    public void Skips_cancelled_and_far_events_and_rejects_other_data()
    {
        Assert.Empty(Read("""{"title":"a","date":"2027-01-05","status":"İptal"},{"title":"b","date":"2027-01-05","status":"cancelled"},{"title":"c","date":"2020-01-05"}"""));
        Assert.Empty(McpCalendar.Read("""{"records":[]}""", From, To).Events!);
        foreach (var other in new[] { "düz metin", "{}", "5", """[{"id":1,"name":"Ali"}]""", """[{"title":"a","date":"yarın"}]""" })
            Assert.Null(McpCalendar.Read(other, From, To).Events);
    }

    [Fact]
    public void Linked_events_join_the_calendar_and_leave_with_the_connection()
    {
        using var calendar = new CalendarService();
        var e = new CalendarEvent("Toplantı", From.AddHours(9), From.AddHours(10), false, "");
        calendar.Link([e with { Title = "Sonra", Start = From.AddHours(12) }, e, e], null);
        Assert.True(calendar.HasSource);
        Assert.Equal(["Toplantı", "Sonra"], calendar.On(From).Select(x => x.Title));
        calendar.Link([e], "hata");
        Assert.Equal("hata", calendar.Error);
        calendar.Link(null, "hata");
        Assert.False(calendar.HasSource);
        Assert.Null(calendar.Error);
        Assert.Empty(calendar.Events);
    }
}

public class QuestionTests
{
    private static AgentQuestion Make() => new("Claude", "Devam?", "", ["Evet", "Hayır"], DateTime.UtcNow.AddSeconds(50));

    [Fact]
    public async Task Only_a_real_button_counts_and_the_first_answer_wins()
    {
        var question = Make();
        question.Choose(1);
        question.Choose(0);
        Assert.Equal(1, await question.Answer);
        foreach (var wrong in new int?[] { null, -1, 2 })
        {
            var closed = Make();
            closed.Choose(wrong);
            Assert.Null(await closed.Answer);
        }
    }

    [Fact]
    public void Text_is_shown_in_full_or_rejected()
    {
        Assert.Equal("Silinsin mi? abc", AgentQuestion.Clean("  Silinsin\r\n\tmi? a\u202Eb\u200Bc ", "question", 200));
        Assert.Throws<ToolException>(() => AgentQuestion.Clean(new string('a', 201), "question", 200));
        Assert.Equal("", AgentQuestion.Clean(null, "detail", 10));
    }

    [Fact]
    public void Options_must_be_distinct_and_few()
    {
        Assert.Equal(["A", "B"], AgentQuestion.CleanOptions([" A", "B "]));
        foreach (var bad in new string?[][] { ["A"], ["A", "a"], ["A", " "], ["A", null], ["1", "2", "3", "4"] })
            Assert.Throws<ToolException>(() => AgentQuestion.CleanOptions(bad));
    }
}

public class AgentActivityTests
{
    [Fact]
    public void Agent_task_shares_the_island_with_music_and_timer()
    {
        Assert.Equal((ActivityKind.Media, ActivityKind.Agent), Activities.Resolve(true, true, TimeSpan.Zero, true, true));
        Assert.Equal((ActivityKind.Agent, ActivityKind.Timer), Activities.Resolve(false, false, TimeSpan.Zero, true, true));
        Assert.Equal((ActivityKind.None, ActivityKind.None), Activities.Resolve(false, false, TimeSpan.Zero, false));
    }

    [Theory]
    [InlineData("claude-code", "Claude")]
    [InlineData("codex-mcp-client", "ChatGPT")]
    [InlineData("", "MCP")]
    public void Client_names_are_readable(string raw, string expected) => Assert.Equal(expected, AgentTask.ClientName(raw));

    [Fact]
    public void Notch_side_width_applies_only_to_the_notch()
    {
        Assert.Equal(48, new Settings { Mode = IslandMode.Notch }.SideExtra);
        Assert.Equal(0, new Settings { Mode = IslandMode.Island }.SideExtra);
        Assert.Equal(100, new Settings { NotchExtra = 5000 }.Normalize().NotchExtra);
        Assert.Empty(new Settings { Connections = null! }.Normalize().Connections);
    }
}
