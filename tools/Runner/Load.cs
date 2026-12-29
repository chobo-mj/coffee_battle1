using System.Diagnostics;
using System.Net.WebSockets;
using System.Text.Json;

/// <summary>실제 웹소켓으로 참가자와 관전자를 흉내 내 전송량과 수신 간격을 잰다.</summary>
static class Load
{
    static byte[] Json(object m) => JsonSerializer.SerializeToUtf8Bytes(m);

    static async Task<ClientWebSocket> Open(Uri http)
    {
        var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("Origin", http.GetLeftPart(UriPartial.Authority));
        await ws.ConnectAsync(new($"ws://{http.Authority}/ws"), default);
        return ws;
    }

    static async Task<(WebSocketMessageType Type, int Length)> Read(ClientWebSocket ws, byte[] buffer)
    {
        var n = 0;
        while (true)
        {
            var r = await ws.ReceiveAsync(buffer.AsMemory(n), default);
            n += r.Count;
            if (r.EndOfMessage) return (r.MessageType, n);
        }
    }

    public static async Task<int> Run(string hostUrl, int players, int seconds, int rounds)
    {
        var uri = new Uri(hostUrl);
        var host = await Open(uri);
        var hostBuffer = new byte[1 << 20];
        async Task Host(object m) => await host.SendAsync(Json(m), WebSocketMessageType.Text, true, default);
        async Task<JsonElement> Until(string type, Func<JsonElement, bool> ok)
        {
            while (true)
            {
                var (t, n) = await Read(host, hostBuffer);
                if (t != WebSocketMessageType.Text) continue;
                var m = JsonDocument.Parse(hostBuffer.AsMemory(0, n)).RootElement.Clone();
                if (m.GetProperty("type").GetString() == type && ok(m)) return m;
            }
        }
        await Host(new { type = "hello", v = 1, hostKey = uri.Fragment.TrimStart('#') });
        await Host(new { type = "add", names = string.Join("\n", Enumerable.Range(1, players).Select(i => $"Load{i:00}")) });
        await Host(new { type = "config", config = new { game = "Disaster", rounds = 1, durationSeconds = seconds, penaltyCount = 1, difficulty = "Hard", collision = "Normal", ai = "Normal", luck = 60 } });
        var state = await Until("host", m => m.GetProperty("slots").GetArrayLength() >= players && m.GetProperty("config").GetProperty("durationSeconds").GetInt32() == seconds);
        var codes = state.GetProperty("slots").EnumerateArray().Take(players).Select(s => s.GetProperty("code").GetString()!).ToList();
        for (var i = 0; i < 5; i++) codes.Add(state.GetProperty("spectatorCode").GetString()!);

        long bytes = 0, largest = 0;
        var gaps = new List<double>();
        var results = 0;
        var tied = false;
        var gate = new object();
        using var stop = new CancellationTokenSource();
        var bots = codes.Select(async (code, index) =>
        {
            var ws = await Open(uri);
            var random = new Random(index);
            await ws.SendAsync(Json(new { type = "hello", v = 1, code }), WebSocketMessageType.Text, true, default);
            await ws.SendAsync(Json(new { type = "ready", ready = true }), WebSocketMessageType.Text, true, default);
            var send = Task.Run(async () =>
            {
                try
                {
                    while (!stop.IsCancellationRequested)
                    {
                        await ws.SendAsync(Json(new { type = "input", x = random.Next(3) - 1, y = random.Next(3) - 1, dash = random.Next(20) == 0 }), WebSocketMessageType.Text, true, default);
                        await Task.Delay(50);
                    }
                }
                catch (WebSocketException) { }
            });
            var buffer = new byte[1 << 18];
            long last = 0;
            try
            {
                while (true)
                {
                    var (type, n) = await Read(ws, buffer);
                    Interlocked.Add(ref bytes, n);
                    if (type == WebSocketMessageType.Binary)
                    {
                        var now = Stopwatch.GetTimestamp();
                        if (last != 0) lock (gate) { gaps.Add(Stopwatch.GetElapsedTime(last, now).TotalMilliseconds); largest = Math.Max(largest, n); }
                        last = now;
                    }
                    else if (type == WebSocketMessageType.Close) return;
                    else if (buffer.AsSpan(0, n).IndexOf("\"type\":\"tiebreak\""u8) >= 0)
                    {
                        // 동점이면 7초 근처에서 누른다. 이 봇은 자동 인계되지 않도록 입력을 계속 보내고 있다.
                        tied = true;
                        last = 0;
                        var wait = JsonDocument.Parse(buffer.AsMemory(0, n)).RootElement.GetProperty("startIn").GetInt32();
                        var ms = random.Next(6000, 8000);
                        _ = Task.Delay(wait + ms).ContinueWith(_ => ws.SendAsync(Json(new { type = "stop", ms }), WebSocketMessageType.Text, true, default));
                    }
                    else if (buffer.AsSpan(0, n).IndexOf("\"type\":\"result\""u8) >= 0) { Interlocked.Increment(ref results); last = 0; }
                }
            }
            catch (WebSocketException) { }
        }).ToArray();
        // 참가자가 모두 들어올 때까지 방장도 계속 읽는다. 서버는 2초 동안 못 받는 연결을 끊는다.
        await Until("host", m => m.GetProperty("slots").EnumerateArray().Count(s => s.GetProperty("ready").GetBoolean()) >= players);
        var before = Interlocked.Read(ref bytes);
        var clock = Stopwatch.StartNew();
        var late = 0.0;
        for (var r = 0; r < rounds; r++)
        {
            var t = Stopwatch.StartNew();
            await Host(new { type = "start" });
            await Until("result", m => !m.TryGetProperty("voidReason", out _));
            late = Math.Max(late, t.Elapsed.TotalSeconds);
            if (r + 1 < rounds)
            {
                await Until("review", m => m.GetProperty("summary").GetBoolean());
                await Host(new { type = "lobby" });
                await Until("lobby", m => m.GetProperty("phase").GetString() == "Lobby");
            }
        }
        await Task.Delay(300);
        var sent = Interlocked.Read(ref bytes) - before;
        lock (gate) gaps.Sort();
        double P(double p) => gaps[(int)((gaps.Count - 1) * p)];
        Console.WriteLine($"접속 {codes.Count}(참가 {players}+관전 5), {rounds}판 × {seconds}초");
        Console.WriteLine($"전송량 {sent * 8 / clock.Elapsed.TotalSeconds / 1e6:0.0} Mbps, 최대 스냅샷 {largest} B");
        Console.WriteLine($"스냅샷 간격 P50 {P(.5):0.0} / P95 {P(.95):0.0} / P99 {P(.99):0.0} / 최대 {P(1):0.0} ms");
        Console.WriteLine($"결과 수신 {results}/{codes.Count * rounds}, 시작→결과 최대 {late:0.00}초 (제한 {seconds}초)");
        if (tied) Console.WriteLine("동점이 나와 7초 맞추기를 했다(제한에 16초를 더함)");
        await stop.CancelAsync();
        return results == codes.Count * rounds && late <= seconds + (tied ? 16 : 0) ? 0 : 1;
    }
}
