using System.Runtime.InteropServices;

namespace DisasterCoffee.Server;

/// <summary>
/// 게임 루프가 쉬는 시간. Windows의 Thread.Sleep(4)는 실제로 8~16ms를 쉬어서 33ms여야 할 전송 간격이 48ms까지 벌어진다.
/// 고해상도 타이머(Windows 10 1803부터)를 쓰고, 쓸 수 없으면 Thread.Sleep으로 쉰다.
/// </summary>
public sealed class Pause : IDisposable
{
    const uint HighResolution = 0x2, ModifyAndWait = 0x10_0002;
    readonly nint timer = OperatingSystem.IsWindows() ? CreateWaitableTimerExW(0, 0, HighResolution, ModifyAndWait) : 0;

    public void Wait(int ms)
    {
        var due = -ms * 10_000L;   // 100ns 단위. 음수는 지금부터라는 뜻이다.
        if (timer == 0 || !SetWaitableTimerEx(timer, in due, 0, 0, 0, 0, 0) || WaitForSingleObject(timer, 1000) != 0) Thread.Sleep(ms);
    }

    public void Dispose()
    {
        if (timer != 0) CloseHandle(timer);
    }

    [DllImport("kernel32", ExactSpelling = true)]
    static extern nint CreateWaitableTimerExW(nint attributes, nint name, uint flags, uint access);
    [DllImport("kernel32", ExactSpelling = true)]
    static extern bool SetWaitableTimerEx(nint timer, in long due, int period, nint routine, nint argument, nint reason, uint tolerance);
    [DllImport("kernel32", ExactSpelling = true)]
    static extern uint WaitForSingleObject(nint handle, uint ms);
    [DllImport("kernel32", ExactSpelling = true)]
    static extern bool CloseHandle(nint handle);
}
