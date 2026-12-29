using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Reflection;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using DisasterCoffee.Core;

namespace DisasterCoffee.Server;

/// <summary>
/// 방장용 서버는 127.0.0.1에만 열고, 방장이 네트워크를 고르면 그 주소에 참가자용 서버를 따로 연다.
/// </summary>
public sealed class WebServer(Room room, int port, X509Certificate2? certificate, string? hostName)
{
    public const int ProtocolVersion = 1;
    const int MaxConnections = 80, MaxMessage = 4096;

    static readonly Dictionary<string, (byte[] Data, string Type, string Tag)> Files = LoadFiles();
    readonly ConcurrentDictionary<string, (int Count, long Until)> failures = new();
    readonly SemaphoreSlim lanGate = new(1);
    WebApplication? local, lan;
    string? lanAddress;
    /// <summary>이 PC의 네트워크 목록. 찾는 데 20ms쯤 걸리므로 바뀔 때만 다시 찾는다.</summary>
    volatile object[] adapters = [];
    readonly Lock finding = new();
    int connections;

    public Action Shutdown { get; set; } = () => { };

    static Dictionary<string, (byte[], string, string)> LoadFiles()
    {
        var asm = Assembly.GetExecutingAssembly();
        var files = new Dictionary<string, (byte[], string, string)>();
        foreach (var name in asm.GetManifestResourceNames().Where(n => n.StartsWith('/')))
        {
            using var s = asm.GetManifestResourceStream(name)!;
            var data = new byte[s.Length];
            s.ReadExactly(data);
            var type = Path.GetExtension(name) switch
            {
                ".html" => "text/html; charset=utf-8",
                ".js" => "text/javascript; charset=utf-8",
                ".css" => "text/css; charset=utf-8",
                ".json" => "application/json",
                ".webp" => "image/webp",
                ".woff2" => "font/woff2",
                ".ogg" => "audio/ogg",
                _ => "text/plain; charset=utf-8",
            };
            files[name.Replace('\\', '/')] = (data, type, $"\"{Convert.ToHexStringLower(SHA256.HashData(data))[..16]}\"");
        }
        return files;
    }

    WebApplication Build(IPAddress address, bool loopback)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Limits.MaxRequestBodySize = 0;
            k.Listen(address, port, o => { if (!loopback && certificate != null) o.UseHttps(certificate, h => h.SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13); });
        });
        if (!loopback && certificate != null) builder.WebHost.UseKestrelHttpsConfiguration();
        var app = builder.Build();
        app.UseWebSockets(new() { KeepAliveInterval = TimeSpan.FromSeconds(10) });
        app.Run(c => Handle(c, loopback));
        return app;
    }

    public async Task StartLocal()
    {
        room.NetworkInfo = Info;
        FindAdapters();
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        local = Build(IPAddress.Loopback, true);
        await local.StartAsync();
    }

    public async Task Stop()
    {
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        if (lan != null) await lan.StopAsync(limit.Token);
        if (local != null) await local.StopAsync(limit.Token);
    }

    object Info() => new
    {
        open = lanAddress != null,
        url = lanAddress == null ? null : $"{(certificate != null ? "https" : "http")}://{hostName ?? lanAddress}:{port}",
        address = lanAddress,
        secure = certificate != null,
        adapters,
    };

    void FindAdapters()
    {
        lock (finding)   // 겹쳐 불려도 나중에 찾은 목록이 남는다
        {
            try
            {
                adapters = [.. from nic in NetworkInterface.GetAllNetworkInterfaces()
                               where nic.OperationalStatus == OperationalStatus.Up && nic.NetworkInterfaceType != NetworkInterfaceType.Loopback
                               from ip in nic.GetIPProperties().UnicastAddresses
                               where ip.Address.AddressFamily == AddressFamily.InterNetwork
                               select new { nic.Name, address = ip.Address.ToString() }];
            }
            catch (NetworkInformationException) { }   // 바뀌는 중이면 곧 다시 알림이 온다
        }
        room.Changed();
    }

    void OnNetworkChanged(object? sender, EventArgs e) => FindAdapters();

    async Task<string?> OpenLan(string? address)
    {
        await lanGate.WaitAsync();
        try
        {
            if (lan != null)
            {
                await lan.StopAsync(new CancellationTokenSource(1000).Token);
                await lan.DisposeAsync();
                (lan, lanAddress) = (null, null);
            }
            if (address == null) return null;
            if (!IPAddress.TryParse(address, out var ip) || !NetworkInterface.GetAllNetworkInterfaces()
                    .SelectMany(n => n.GetIPProperties().UnicastAddresses).Any(u => u.Address.Equals(ip))) return "이 PC의 네트워크 주소가 아니에요.";
            var app = Build(ip, false);
            try { await app.StartAsync(); }
            catch (Exception e) when (e is IOException or SocketException or InvalidOperationException)
            {
                await app.DisposeAsync();
                return e is InvalidOperationException ? "이 인증서로는 접속을 열 수 없어요. 서버 인증용으로 발급한 인증서인지 확인해 주세요."
                    : $"{address}:{port}을 열지 못했어요. 다른 프로그램이 이미 쓰고 있는지 확인해 주세요.";
            }
            (lan, lanAddress) = (app, address);
            return null;
        }
        finally
        {
            lanGate.Release();
            FindAdapters();
        }
    }

    // ───────── 요청 처리 ─────────

    async Task Handle(HttpContext c, bool loopback)
    {
        var headers = c.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers["Referrer-Policy"] = "no-referrer";
        headers.ContentSecurityPolicy = "default-src 'self'; connect-src 'self' ws: wss:; img-src 'self' blob:; frame-ancestors 'none'; base-uri 'none'";
        // 다른 도메인이 이 PC 주소를 가리키게 하는 공격(DNS rebinding)을 막는다.
        var host = c.Request.Host.Host;
        if (!IPAddress.TryParse(host, out _) && host != "localhost" && !string.Equals(host, hostName, StringComparison.OrdinalIgnoreCase))
        {
            c.Response.StatusCode = 400;
            return;
        }
        var path = c.Request.Path.Value ?? "/";
        if (path == "/ws") { await Socket(c, loopback); return; }
        if (c.Request.Method is not ("GET" or "HEAD")) { c.Response.StatusCode = 405; return; }
        if (path == "/health") { await c.Response.WriteAsJsonAsync(new { status = "ok", protocolVersion = ProtocolVersion }); return; }
        if (path == "/") path = "/index.html";
        if (path == "/host") path = loopback ? "/host.html" : "";
        else if (path == "/host.html") path = "";
        if (!Files.TryGetValue(path, out var file)) { c.Response.StatusCode = 404; return; }
        headers.ETag = file.Tag;
        headers.CacheControl = "no-cache";   // 매번 ETag만 확인하고 바뀐 파일만 받는다.
        if (c.Request.Headers.IfNoneMatch == file.Tag) { c.Response.StatusCode = 304; return; }
        c.Response.ContentType = file.Type;
        c.Response.ContentLength = file.Data.Length;
        if (c.Request.Method == "GET") await c.Response.Body.WriteAsync(file.Data);
    }

    async Task Socket(HttpContext c, bool loopback)
    {
        if (!c.WebSockets.IsWebSocketRequest) { c.Response.StatusCode = 400; return; }
        if (!Uri.TryCreate(c.Request.Headers.Origin, UriKind.Absolute, out var origin) || origin.Authority != new Uri($"{c.Request.Scheme}://{c.Request.Host}").Authority)
        {
            c.Response.StatusCode = 403;
            return;
        }
        if (Interlocked.Increment(ref connections) > MaxConnections)
        {
            Interlocked.Decrement(ref connections);
            c.Response.StatusCode = 503;
            return;
        }
        using var socket = await c.WebSockets.AcceptWebSocketAsync();
        var client = new Client(socket, loopback);
        var sender = client.SendLoop();
        try
        {
            await Receive(socket, client, c.Connection.RemoteIpAddress?.ToString() ?? "");
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException) { }
        finally
        {
            Interlocked.Decrement(ref connections);
            room.Leave(client);
            await Task.Delay(100);   // 마지막 오류 안내가 나갈 시간을 준다.
            client.Close();
            await sender;
        }
    }

    async Task Receive(WebSocket socket, Client client, string ip)
    {
        var buffer = new byte[MaxMessage];
        using (var hello = CancellationTokenSource.CreateLinkedTokenSource(client.Closed))
        {
            hello.CancelAfter(TimeSpan.FromSeconds(5));
            if (await Read(socket, buffer, hello.Token) is not { } first) return;
            if (Text(first, "type") != "hello") return;
            var error = first.TryGetProperty("v", out var v) && v.GetInt32() == ProtocolVersion ? null : "PROTOCOL_MISMATCH";
            // 6자리 코드만 대입을 막는다. 방장 키와 토큰은 대입할 수 없을 만큼 길고, 함께 막으면 열어 둔 옛 방장 창들이 새 방장 창을 막는다.
            var code = Text(first, "code")?.Trim().ToUpperInvariant();
            if (error == null && code != null && TooManyFailures(ip)) error = "TOO_MANY_TRIES";
            if (error == null)
            {
                error = room.Join(client, code, Text(first, "token"), Text(first, "hostKey"),
                    Text(first, "name"), first.TryGetProperty("auto", out var auto) && auto.GetBoolean());
                if (code != null && error == "INVALID_CODE") Failed(ip);
            }
            if (error != null)
            {
                client.Send(new { type = "error", code = error });
                return;
            }
        }
        // 토큰 버킷: 초당 60개까지, 순간 90개까지 허용
        double budget = 90;
        var last = Environment.TickCount64;
        while (await Read(socket, buffer, client.Closed) is { } m)
        {
            var now = Environment.TickCount64;
            budget = Math.Min(90, budget + (now - last) * .06) - 1;
            last = now;
            if (budget < -200) return;
            if (budget < 0) continue;
            switch (Text(m, "type"))
            {
                case "input": room.Input(client, m.GetProperty("x").GetDouble(), m.GetProperty("y").GetDouble(), m.GetProperty("dash").GetBoolean()); break;
                case "review": room.ReviewAction(client, Text(m, "roundId"), Text(m, "action") ?? ""); break;
                case "ready": room.SetReady(client, m.GetProperty("ready").GetBoolean()); break;
                case "auto": room.SetAuto(client, m.GetProperty("on").GetBoolean()); break;
                case "look": room.SetLook(client, m.GetProperty("skin").GetInt32(), m.GetProperty("color").GetInt32()); break;
                case "stop": room.StopTimer(client, m.GetProperty("ms").GetInt32()); break;
                case "draw": room.Draw(client, [.. m.GetProperty("points").EnumerateArray().Select(p => p.GetInt32())]); break;
                case "pick" or "steer" or "use" or "cheer" or "boost":
                    room.RaceAct(client, Text(m, "type")!, m.TryGetProperty("value", out var value) ? value.GetInt32() : 0);
                    break;
                case "ping":
                    client.Rtt = Math.Clamp(m.GetProperty("rtt").GetInt32(), -1, 9999);
                    client.Send(new { type = "pong", t = m.GetProperty("t").GetDouble() });
                    break;
                case { } type when client.Role == Role.Host:
                    var error = type == "play" ? room.HostPlay(client, Text(m, "id") is { Length: > 0 } id ? id : null) : await HostCommand(type, m);
                    client.Send(new { type = "reply", command = type, error });
                    break;
            }
        }
    }

    async Task<string?> HostCommand(string type, JsonElement m)
    {
        switch (type)
        {
            case "add": return room.AddPlayers(Text(m, "names") ?? "");
            case "edit":
                bool? enabled = m.TryGetProperty("enabled", out var e) ? e.GetBoolean() : null;
                return room.EditPlayer(Text(m, "id") ?? "", Text(m, "name"), enabled, m.TryGetProperty("remove", out _), m.TryGetProperty("newCode", out _));
            case "config": return room.SetConfig(m.GetProperty("config"));
            case "start": return room.Start();
            case "abort": return room.Abort("방장이 중단해 무효");
            case "lobby": room.BackToLobby(); return null;
            case "clearHistory": room.ClearHistory(); return null;
            case "openLan": return await OpenLan(Text(m, "address"));
            case "closeLan": return await OpenLan(null);
            case "refresh": FindAdapters(); return null;
            case "shutdown": Shutdown(); return null;
            default: return "알 수 없는 명령이에요.";
        }
    }

    static string? Text(JsonElement m, string name) =>
        m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static async Task<JsonElement?> Read(WebSocket socket, byte[] buffer, CancellationToken ct)
    {
        var length = 0;
        while (true)
        {
            var r = await socket.ReceiveAsync(buffer.AsMemory(length), ct);
            if (r.MessageType != WebSocketMessageType.Text) return null;
            length += r.Count;
            if (r.EndOfMessage) break;
            if (length == buffer.Length) return null;   // 4KiB를 넘는 메시지는 연결을 끊는다.
        }
        using var doc = JsonDocument.Parse(buffer.AsMemory(0, length), new() { MaxDepth = 8 });
        return doc.RootElement.Clone();
    }

    bool TooManyFailures(string ip) => failures.TryGetValue(ip, out var f) && f.Until > Environment.TickCount64 && f.Count >= 5;

    void Failed(string ip)
    {
        var now = Environment.TickCount64;
        failures.AddOrUpdate(ip, (1, now + 60_000), (_, f) => f.Until > now ? (f.Count + 1, f.Until) : (1, now + 60_000));
    }
}
