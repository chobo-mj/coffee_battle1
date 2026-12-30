using System.Runtime.InteropServices;

namespace DisasterCoffee.Server;

/// <summary>이미 실행 중인 Edge가 시작 옵션을 무시해도 이번에 연 앱 창만 최대화한다.</summary>
internal static class HostWindow
{
    const int Maximize = 3;

    public static IEnumerable<nint> OpenWindows()
    {
        if (!OperatingSystem.IsWindows()) yield break;
        nint handle = 0;
        while ((handle = FindWindowExW(0, handle, "Chrome_WidgetWin_1", "오늘 누가 쏴? · 방장")) != 0)
            yield return handle;
    }

    public static async Task MaximizeNewAsync(HashSet<nint> previous, CancellationToken stop)
    {
        if (!OperatingSystem.IsWindows()) return;
        for (var i = 0; i < 80 && !stop.IsCancellationRequested; i++)
        {
            var window = OpenWindows().FirstOrDefault(h => !previous.Contains(h));
            if (window != 0)
            {
                ShowWindowAsync(window, Maximize);
                return;
            }
            await Task.Delay(100, stop);
        }
    }

    [DllImport("user32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern nint FindWindowExW(nint parent, nint after, string className, string title);

    [DllImport("user32", ExactSpelling = true)]
    static extern bool ShowWindowAsync(nint window, int command);
}
