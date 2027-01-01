using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using DinamikAda.Core;

namespace DinamikAda.Services;

/// <summary>
/// Claude ve ChatGPT "DinamikAda.exe --mcp" komutunu başlatır; bu küçük köprü araç çağrılarını açık olan adaya iletir.
/// Ağ kapısı açılmaz: boruya yalnızca aynı Windows kullanıcısı bağlanabilir.
/// </summary>
public sealed class AgentBridge(Func<string, string, JsonObject, CancellationToken, Task<string>> run) : IDisposable
{
    private const int MaxClients = 8;
    private CancellationTokenSource? _stop;

    /// <summary>Testler gerçek uygulamayla karışmasın diye değiştirilebilir.</summary>
    internal static string PipeName { get; set; } = "DinamikAda-mcp-" + Environment.UserName;

    public void Start()
    {
        if (_stop is not null) return;
        _stop = new CancellationTokenSource();
        var token = _stop.Token;
        Safe.Forget("MCP köprüsü", () => Task.Run(() => ListenAsync(token), token));
    }

    public void Dispose()
    {
        _stop?.Cancel();
        _stop?.Dispose();
        _stop = null;
    }

    private async Task ListenAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = new NamedPipeServerStream(PipeName, PipeDirection.InOut, MaxClients, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Bütün bağlantılar dolu veya istemci bağlanırken vazgeçti.
                pipe?.Dispose();
                await Task.Delay(300, stop);
                continue;
            }
            catch (OperationCanceledException)
            {
                pipe?.Dispose();
                throw;
            }

            var connected = pipe;
            Safe.Forget("MCP isteği", () => ServeAsync(connected, stop));
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken stop)
    {
        await using (pipe)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(TimeSpan.FromSeconds(15));
            try
            {
                using var reader = new StreamReader(pipe, Encoding.UTF8, false, 4096, true);
                if (await reader.ReadLineAsync(limit.Token) is not { } line || JsonNode.Parse(line) is not JsonObject envelope) return;
                var client = AgentTask.ClientName(McpServer.Text(envelope["client"]) ?? "");
                var server = new McpServer((tool, input, cancel) => run(client, tool, input, cancel));
                var message = envelope["message"]?.ToJsonString() ?? "";
                // Kullanıcı yanıtı dakikalar sürebilir; süre sınırı yerine karşı tarafın hâlâ orada olduğuna bakılır.
                using var gone = CancellationTokenSource.CreateLinkedTokenSource(stop);
                var watch = WatchAsync(reader, gone);
                try
                {
                    // Araçlar arayüze dokunur, bu yüzden arayüz iş parçacığında çalışır.
                    var reply = await await Application.Current.Dispatcher.InvokeAsync(() => server.HandleAsync(message, gone.Token));
                    if (reply is null) return;
                    using var write = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    write.CancelAfter(TimeSpan.FromSeconds(15));
                    await pipe.WriteAsync(Encoding.UTF8.GetBytes(reply + "\n"), write.Token);
                    await pipe.FlushAsync(write.Token);
                }
                finally
                {
                    await gone.CancelAsync();
                    await watch;
                }
            }
            catch (Exception e) when (e is IOException or JsonException)
            {
                // Karşı taraf kapandı veya anlamsız veri gönderdi.
            }
        }
    }

    /// <summary>Köprü tek istek gönderir; sonrasında okunan her şey bağlantının bittiği anlamına gelir.</summary>
    private static async Task WatchAsync(StreamReader reader, CancellationTokenSource gone)
    {
        try { await reader.ReadLineAsync(gone.Token); }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { /* Bağlantı bitti. */ }
        await gone.CancelAsync();
    }

    /// <summary>"--mcp" kipi: standart girdiyi okur, standart çıktıya yazar. Pencere açmaz.</summary>
    public static void RunStdio(Stream input, Stream output)
    {
        using var reader = new StreamReader(input, new UTF8Encoding(false));
        using var writer = new StreamWriter(output, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        var local = new McpServer((_, _, _) => throw new ToolException("Not available"));
        var client = "";
        var gate = new Lock();
        var waiting = new ConcurrentDictionary<string, CancellationTokenSource>();
        void Write(string? reply)
        {
            if (reply is null) return;
            lock (gate) writer.WriteLine(reply);
        }

        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            JsonObject? message = null;
            try { message = JsonNode.Parse(line) as JsonObject; }
            catch (JsonException) { /* Hata yanıtını sunucu üretir. */ }

            var parameters = message?["params"] as JsonObject;
            var info = parameters?["clientInfo"] ?? (parameters?["_meta"] as JsonObject)?[Mcp.ClientKey];
            client = McpServer.Text((info as JsonObject)?["name"]) ?? client;
            var method = McpServer.Text(message?["method"]);
            if (method == "notifications/cancelled" && parameters?["requestId"] is { } cancelled)
            {
                if (waiting.TryRemove(cancelled.ToJsonString(), out var source)) source.Cancel();
                continue;
            }

            if (message?["id"] is not { } id || method != "tools/call")
            {
                Write(local.HandleAsync(line).GetAwaiter().GetResult());
                continue;
            }

            var (asker, request, key, stop) = (client, message, id.ToJsonString(), new CancellationTokenSource());
            var work = Task.Run(async () =>
            {
                try { Write(await ForwardAsync(asker, request, stop.Token)); }
                catch (OperationCanceledException) { /* Vazgeçilen isteğe yanıt verilmez. */ }
                finally { waiting.TryRemove(key, out _); }
            });
            // Soru yanıt beklerken diğer iletiler işlenmeye devam eder; öteki araçlar sırayla çalışır.
            if (McpServer.Text(parameters?["name"]) != "ask_user") work.GetAwaiter().GetResult();
            else if (!work.IsCompleted) waiting[key] = stop;
        }

        // İstemci kapandı: adada bekleyen sorusu varsa o da kalksın.
        foreach (var source in waiting.Values) source.Cancel();
    }

    private static async Task<string> ForwardAsync(string client, JsonObject message, CancellationToken stop)
    {
        try
        {
            await using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
            await pipe.ConnectAsync(2000, stop);
            var envelope = new JsonObject { ["client"] = client, ["message"] = message.DeepClone() };
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(envelope.ToJsonString() + "\n"), stop);
            await pipe.FlushAsync(stop);
            using var reader = new StreamReader(pipe, Encoding.UTF8, false, 4096, true);
            if (await reader.ReadLineAsync(stop) is { } reply) return reply;
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException)
        {
            // Aşağıdaki açıklama yapay zekâya gider.
        }

        var modern = (message["params"]?["_meta"] as JsonObject)?[Mcp.VersionKey] is not null;
        return McpServer.Failure(message["id"]!, "Dinamik Ada is not running, or AI access is turned off in its settings.", modern);
    }
}

public enum AgentApp { ClaudeDesktop, ClaudeCode, ChatGpt }

/// <summary>Adayı Claude ve ChatGPT'nin MCP listesine ekler, çıkarır. Değiştirmeden önce dosyanın yedeğini alır.</summary>
public static partial class AgentSetup
{
    public const string Name = "dinamik-ada";
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = McpServer.Json.Encoder };
    private static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>Mağaza paketi olarak kurulan Claude ayarını kendi klasöründe tutabilir; oradaki dosya varsa o geçerlidir.</summary>
    public static string ClaudeDesktopFile
    {
        get
        {
            const string file = "claude_desktop_config.json";
            var packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
            var packaged = Directory.Exists(packages)
                ? Directory.GetDirectories(packages, "Claude_*").Select(p => Path.Combine(p, "LocalCache", "Roaming", "Claude", file)).FirstOrDefault(File.Exists)
                : null;
            return packaged ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Claude", file);
        }
    }

    public static string ClaudeCodeFile => Path.Combine(Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") is { Length: > 0 } folder ? folder : Home, ".claude.json");

    /// <summary>Codex CLI, editör eklentisi ve ChatGPT masaüstü uygulaması bu dosyayı ortak kullanır.</summary>
    public static string ChatGptFile => Path.Combine(
        Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } folder ? folder : Path.Combine(Home, ".codex"), "config.toml");

    public static bool IsInstalled(AgentApp app) => app switch
    {
        AgentApp.ClaudeDesktop => Directory.Exists(Path.GetDirectoryName(ClaudeDesktopFile)),
        AgentApp.ClaudeCode => FindClaude() is not null,
        _ => Directory.Exists(Path.GetDirectoryName(ChatGptFile)),
    };

    public static bool IsConnected(AgentApp app, string exe)
    {
        try
        {
            return app switch
            {
                AgentApp.ClaudeDesktop => HasJson(ClaudeDesktopFile, exe),
                AgentApp.ClaudeCode => HasJson(ClaudeCodeFile, exe),
                _ => File.Exists(ChatGptFile) && File.ReadAllText(ChatGptFile) is var text && Section().Match(text) is { Success: true } m && m.Value.Contains(Toml(exe)),
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return false;
        }
    }

    public static async Task ConnectAsync(AgentApp app, string exe)
    {
        switch (app)
        {
            case AgentApp.ClaudeDesktop:
                EditFile(ClaudeDesktopFile, text => AddJson(text, exe));
                break;
            case AgentApp.ClaudeCode:
                // Claude Code bu dosyayı sürekli yazdığı için kendi komutuyla eklenir.
                await ClaudeAsync(false, "mcp", "remove", "--scope", "user", Name);
                await ClaudeAsync(true, "mcp", "add", "--scope", "user", Name, "--", exe, "--mcp");
                break;
            default:
                EditFile(ChatGptFile, text => AddToml(text, exe));
                break;
        }
    }

    public static async Task DisconnectAsync(AgentApp app)
    {
        switch (app)
        {
            case AgentApp.ClaudeDesktop:
                EditFile(ClaudeDesktopFile, RemoveJson);
                break;
            case AgentApp.ClaudeCode:
                await ClaudeAsync(true, "mcp", "remove", "--scope", "user", Name);
                break;
            default:
                EditFile(ChatGptFile, RemoveToml);
                break;
        }
    }

    internal static string AddJson(string text, string exe)
    {
        var root = ParseRoot(text);
        if (root["mcpServers"] is not JsonObject servers) root["mcpServers"] = servers = [];
        servers[Name] = new JsonObject { ["command"] = exe, ["args"] = new JsonArray("--mcp") };
        return root.ToJsonString(Indented);
    }

    internal static string RemoveJson(string text)
    {
        var root = ParseRoot(text);
        (root["mcpServers"] as JsonObject)?.Remove(Name);
        return root.ToJsonString(Indented);
    }

    internal static string AddToml(string text, string exe)
    {
        if (InlineServers().IsMatch(text)) throw new InvalidDataException();
        text = RemoveToml(text).TrimEnd();
        var line = text.Contains("\r\n") ? "\r\n" : "\n";
        return (text.Length == 0 ? "" : text + line + line)
               + $"[mcp_servers.{Name}]{line}command = {Toml(exe)}{line}args = [\"--mcp\"]{line}";
    }

    internal static string RemoveToml(string text) => Section().Replace(text, "");

    private static string Toml(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    private static JsonObject ParseRoot(string text) =>
        string.IsNullOrWhiteSpace(text) ? [] : JsonNode.Parse(text, null, Lenient) as JsonObject ?? throw new InvalidDataException();

    private static bool HasJson(string file, string exe) =>
        File.Exists(file) && ParseRoot(File.ReadAllText(file))["mcpServers"]?[Name]?["command"]?.GetValue<string>() is { } command
        && command.Equals(exe, StringComparison.OrdinalIgnoreCase);

    private static void EditFile(string file, Func<string, string> edit)
    {
        var old = File.Exists(file) ? File.ReadAllText(file) : "";
        var changed = edit(old); // Dosya bozuksa burada hata verir ve üzerine yazılmaz.
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        if (old.Length > 0) File.Copy(file, file + ".dinamik-ada-yedek", true);
        var temp = file + ".dinamik-ada-tmp";
        File.WriteAllText(temp, changed);
        File.Move(temp, file, true);
    }

    private static string? FindClaude()
    {
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Append(Path.Combine(Home, ".local", "bin"));
        return folders.SelectMany(f => new[] { "claude.exe", "claude.cmd" }.Select(n => Path.Combine(f.Trim('"'), n))).FirstOrDefault(File.Exists);
    }

    private static async Task ClaudeAsync(bool required, params string[] arguments)
    {
        var start = new ProcessStartInfo(FindClaude() ?? throw new FileNotFoundException())
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Home,
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var (output, error) = (process.StandardOutput.ReadToEndAsync(limit.Token), process.StandardError.ReadToEndAsync(limit.Token));
        try
        {
            await process.WaitForExitAsync(limit.Token);
            await Task.WhenAll(output, error);
        }
        catch (OperationCanceledException)
        {
            process.Kill(true);
            throw new IOException();
        }

        if (required && process.ExitCode != 0) throw new IOException("claude çıkış kodu " + process.ExitCode);
    }

    /// <summary>Kendi bölümümüz: başlığından sonraki ilk yabancı başlığa kadar, alt tabloları dahil.</summary>
    [GeneratedRegex("""(?m)^[ \t]*\[mcp_servers\.(?:dinamik-ada|"dinamik-ada")(?:\.[^\]\r\n]+)?\][^\n]*(?:\n(?![ \t]*\[)[^\n]*)*\n?""")]
    private static partial Regex Section();

    [GeneratedRegex("""(?m)^[ \t]*mcp_servers[ \t]*=""")]
    private static partial Regex InlineServers();
}

public sealed class ConnectionState(McpConnection config)
{
    public McpConnection Config { get; internal set; } = config;

    /// <summary>Yalnızca okuyan ve girdi istemeyen araçlar; ada bunların dışındakini çalıştırmaz.</summary>
    public IReadOnlyList<McpTool> Tools { get; internal set; } = [];
    public string? Error { get; internal set; }
    public bool Busy { get; internal set; }
    public string Tool { get; internal set; } = "";
    public IReadOnlyList<string> Lines { get; internal set; } = [];

    /// <summary>Sunucuda takvim veren bir araç bulundu mu?</summary>
    public bool HasCalendar => CalendarTool is not null;

    /// <summary>Takvim okunana kadar null.</summary>
    public IReadOnlyList<CalendarEvent>? CalendarEvents { get; internal set; }

    internal McpTool? CalendarTool;
    internal string? CalendarError;
    internal DateTime NextCalendar, CalendarAt;
    internal bool CalendarBusy;
    internal McpClient? Client;
    internal IReadOnlyList<string>? Baseline;
    internal string BaselineTool = "";
    internal string Signature = "";
    internal DateTime NextWatch;
    internal int Turn;
}

/// <summary>Kullanıcının eklediği MCP sunucularını okur, seçilen sonucu izler.</summary>
public sealed class ConnectionService : IDisposable
{
    private static readonly TimeSpan WatchEvery = TimeSpan.FromMinutes(5), CalendarEvery = TimeSpan.FromMinutes(15);
    private const int MaxCalendarPages = 5;
    private readonly List<ConnectionState> _states = [];

    public IReadOnlyList<ConnectionState> States => _states;

    public event Action? Changed;

    /// <summary>İzlenen sonuç değişti: bağlantı ve değişen satır.</summary>
    public event Action<ConnectionState, string>? WatchChanged;

    public event Action? CalendarChanged;

    /// <summary>Bütün sunuculardaki etkinlikler; hiçbirinde takvim yoksa null.</summary>
    public IReadOnlyList<CalendarEvent>? CalendarEvents => _states.Any(s => s.CalendarEvents is not null) ? [.. _states.SelectMany(s => s.CalendarEvents ?? [])] : null;

    public string? CalendarError => _states.Where(s => s.CalendarEvents is not null).Select(s => s.CalendarError).FirstOrDefault(e => e is not null);

    public void Configure(IReadOnlyList<McpConnection> connections)
    {
        var changed = _states.RemoveAll(s =>
        {
            if (connections.Any(c => c.Id == s.Config.Id && Signature(c) == s.Signature)) return false;
            s.Client?.Dispose();
            return true;
        }) > 0;
        foreach (var connection in connections)
        {
            if (_states.FirstOrDefault(s => s.Config.Id == connection.Id) is { } known)
            {
                known.Config = connection;
                if (!connection.SyncCalendar) (known.CalendarEvents, known.CalendarError, known.NextCalendar) = (null, null, default);
                continue;
            }

            if (connection.Address is not { } address) continue;
            _states.Add(new ConnectionState(connection) { Client = new McpClient(address, connection.Token), Signature = Signature(connection) });
            changed = true;
        }

        if (changed) Changed?.Invoke();
        CalendarChanged?.Invoke();
    }

    public void Poll()
    {
        var now = DateTime.UtcNow;
        foreach (var state in _states)
        {
            if (state.Config.SyncCalendar && !state.CalendarBusy && now >= state.NextCalendar)
            {
                state.NextCalendar = now + CalendarEvery;
                Safe.Forget("MCP takvimi", () => LoadCalendarAsync(state));
            }

            if (state.Config.WatchTool.Length == 0 || state.Busy || now < state.NextWatch) continue;
            state.NextWatch = now + WatchEvery;
            Safe.Forget("MCP izleme", () => LoadAsync(state, state.Config.WatchTool, false));
        }
    }

    /// <summary>Takvim sekmesi açılınca son okuma bir dakikadan eskiyse sıradaki yoklamada yenilenir.</summary>
    public void RefreshCalendars()
    {
        var old = DateTime.UtcNow.AddMinutes(-1);
        foreach (var state in _states)
            if (state.CalendarEvents is not null && state.CalendarAt < old) state.NextCalendar = default;
    }

    /// <summary>Aracı çalıştırıp sonucunu gösterir. Araç verilmezse uygun olan seçilir.</summary>
    public void Show(ConnectionState state, string? tool = null) =>
        Safe.Forget("MCP okuma", () => LoadAsync(state, tool ?? "", true));

    public void Dispose()
    {
        foreach (var state in _states) state.Client?.Dispose();
        _states.Clear();
    }

    /// <summary>Kaydetmeden önce dener. Başarılıysa kullanılabilir araç sayısını döner.</summary>
    public static async Task<int> TestAsync(Uri address, string token)
    {
        using var client = new McpClient(address, token);
        return Usable(await client.ListToolsAsync()).Count;
    }

    internal void Inject(ConnectionState state) => _states.Add(state);

    private static string Signature(McpConnection c) => c.AddressSecret + "|" + c.TokenSecret;

    private static List<McpTool> Usable(IEnumerable<McpTool> tools) => [.. tools.Where(t => t is { ReadOnly: true, NeedsInput: false })];

    private async Task ReadToolsAsync(ConnectionState state, McpClient client)
    {
        if (state.Tools.Count > 0 || state.CalendarTool is not null) return;
        var all = await client.ListToolsAsync();
        state.Tools = Usable(all);
        var calendars = all.Where(t => t is { ReadOnly: true, Calendar: not null }).ToList();
        // Türü açıkça seçilebilen araç, yalnızca adından tanınana yeğlenir.
        state.CalendarTool = calendars.FirstOrDefault(t => t.NeedsInput) ?? calendars.FirstOrDefault();
    }

    private async Task LoadCalendarAsync(ConnectionState state)
    {
        if (state.Client is not { } client) return;
        state.CalendarBusy = true;
        var known = state.HasCalendar;
        try
        {
            await ReadToolsAsync(state, client);
            if (state.CalendarTool is not { } tool) return;
            var today = DateTime.Today;
            var events = new List<CalendarEvent>();
            var input = tool.Calendar;
            for (var page = 0; page < MaxCalendarPages && input is not null; page++)
            {
                var text = await client.CallAsync(tool.Name, input);
                var (found, rows) = await Task.Run(() => McpCalendar.Read(text, today.AddDays(-45), today.AddDays(120)));
                if (found is null)
                {
                    if (page == 0) return; // Adı takvime benziyor ama sonucu değil.
                    break;
                }

                events.AddRange(found);
                input = McpCalendar.NextPage(input, rows);
            }

            if (!state.Config.SyncCalendar) return; // Okurken kapatıldı.
            (state.CalendarEvents, state.CalendarError, state.CalendarAt) = (events, null, DateTime.UtcNow);
        }
        catch (McpException e)
        {
            // Son bilinen etkinlikler ekranda kalır.
            state.CalendarError = Loc.T("Takvim yenilenemedi. ", "Couldn't refresh the calendar. ") + e.Message;
            state.NextCalendar = DateTime.UtcNow.AddMinutes(2);
        }
        finally
        {
            state.CalendarBusy = false;
            CalendarChanged?.Invoke();
            if (known != state.HasCalendar) Changed?.Invoke();
        }
    }

    private async Task LoadAsync(ConnectionState state, string tool, bool visible)
    {
        if (state.Client is not { } client) return;
        var turn = ++state.Turn;
        state.Busy = true;
        if (visible) Changed?.Invoke();
        try
        {
            await ReadToolsAsync(state, client);
            if (tool.Length == 0) tool = Default(state);
            if (state.Tools.All(t => t.Name != tool)) // Araç kaldırılmış veya artık salt okunur değil.
            {
                if (state.Turn == turn) state.Error = state.Tools.Count == 0 ? Loc.T("Bu sunucuda gösterilebilecek bir araç yok.", "This server has no tool that can be shown.") : null;
                return;
            }

            var lines = McpText.Lines(await client.CallAsync(tool));
            Compare(state, tool, lines);
            if (state.Turn != turn) return; // Kullanıcı bu arada başka bir aracı seçti.
            state.Error = null;
            if (visible || state.Tool == tool || state.Tool.Length == 0) (state.Tool, state.Lines) = (tool, lines);
        }
        catch (McpException e)
        {
            if (state.Turn == turn) state.Error = e.Message;
        }
        finally
        {
            if (state.Turn == turn)
            {
                state.Busy = false;
                Changed?.Invoke();
            }
        }
    }

    private static string Default(ConnectionState state)
    {
        if (state.Tools.Any(t => t.Name == state.Config.WatchTool)) return state.Config.WatchTool;
        return (state.Tools.FirstOrDefault(t => t.Name.Contains("overview") || t.Name.Contains("status")) ?? state.Tools.FirstOrDefault())?.Name ?? "";
    }

    private void Compare(ConnectionState state, string tool, List<string> lines)
    {
        if (tool != state.Config.WatchTool) return;
        var before = state.BaselineTool == tool ? state.Baseline : null;
        (state.Baseline, state.BaselineTool) = (lines, tool);
        if (before is not null && McpText.FirstChange(before, lines) is { } change) WatchChanged?.Invoke(state, change);
    }
}
