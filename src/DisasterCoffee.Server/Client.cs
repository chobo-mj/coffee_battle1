using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;

namespace DisasterCoffee.Server;

public enum Role { Player, Spectator, Host }

/// <summary>웹소켓 연결 하나. 스냅샷은 최신 것만 남기고, 제어 메시지는 순서대로 보낸다.</summary>
public sealed class Client(WebSocket socket, bool viaLoopback)
{
    static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(2);

    readonly Channel<byte[]> control = Channel.CreateBounded<byte[]>(256);
    readonly SemaphoreSlim signal = new(0);
    readonly CancellationTokenSource closed = new();
    byte[]? snapshot;

    public bool ViaLoopback => viaLoopback;
    public Role Role { get; set; }
    public Slot? Slot { get; set; }
    public int Rtt { get; set; } = -1;
    public CancellationToken Closed => closed.Token;

    public void Send(object message)
    {
        // 제어 큐가 가득 찰 만큼 느린 연결은 끊는다. 다시 접속하면 전체 상태를 받는다.
        if (control.Writer.TryWrite(JsonSerializer.SerializeToUtf8Bytes(message, Json.Options))) signal.Release();
        else Close();
    }

    public void SendSnapshot(byte[] data)
    {
        if (Interlocked.Exchange(ref snapshot, data) == null) signal.Release();
    }

    public void Close() => closed.Cancel();

    /// <summary>방금 보낸 안내가 나갈 시간을 주고 닫는다.</summary>
    public void CloseSoon() => closed.CancelAfter(100);

    public async Task SendLoop()
    {
        try
        {
            while (true)
            {
                await signal.WaitAsync(closed.Token);
                if (control.Reader.TryRead(out var text)) await Write(text, WebSocketMessageType.Text);
                else if (Interlocked.Exchange(ref snapshot, null) is { } data) await Write(data, WebSocketMessageType.Binary);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or WebSocketException or ObjectDisposedException) { }
        finally
        {
            Close();
            // 닫기 인사를 보내 이미 보낸 안내가 상대에게 도착하게 한다. 응답 없는 연결만 강제로 끊는다.
            try
            {
                using var limit = new CancellationTokenSource(SendTimeout);
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, limit.Token);
            }
            catch (Exception e) when (e is OperationCanceledException or WebSocketException or ObjectDisposedException or InvalidOperationException) { socket.Abort(); }
        }
    }

    async Task Write(byte[] data, WebSocketMessageType type)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(closed.Token);
        timeout.CancelAfter(SendTimeout);
        await socket.SendAsync(data, type, true, timeout.Token);
    }
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 8,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };
}
