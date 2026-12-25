using System.Diagnostics;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using DisasterCoffee.Server;

Console.OutputEncoding = Encoding.UTF8;

static bool Open(string file, string arguments = "")
{
    try { Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = true }); return true; }
    catch (Exception e) when (e is System.ComponentModel.Win32Exception or PlatformNotSupportedException or FileNotFoundException) { return false; }
}

string? Option(string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

if (args.Contains("--help"))
{
    Console.WriteLine("""
        DisasterCoffee [옵션]
          --port 8080          사용할 포트
          --data <폴더>        명단/기록 저장 폴더
          --cert <파일.pfx>    참가자용 HTTPS 인증서 (비밀번호는 환경변수 DISASTERCOFFEE_CERT_PASSWORD)
          --hostname <이름>    인증서에 적힌 사내 DNS 이름
          --no-browser         방장 화면을 자동으로 열지 않음
        """);
    return 0;
}

if (!int.TryParse(Option("--port") ?? "8080", out var port) || port is < 1 or > 65535)
{
    Console.Error.WriteLine("포트 번호가 올바르지 않아요.");
    return 1;
}
var data = Option("--data") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DisasterCoffee");
X509Certificate2? cert = null;
if (Option("--cert") is { } file)
{
    try { cert = X509CertificateLoader.LoadPkcs12FromFile(file, Environment.GetEnvironmentVariable("DISASTERCOFFEE_CERT_PASSWORD")); }
    catch (Exception e) when (e is IOException or System.Security.Cryptography.CryptographicException)
    {
        Console.Error.WriteLine($"인증서를 열지 못했어요: {e.Message}");
        return 1;
    }
}

var room = new Room(new Storage(data));
room.Load();
using var stop = new CancellationTokenSource();
var server = new WebServer(room, port, cert, Option("--hostname")) { Shutdown = stop.Cancel };
try { await server.StartLocal(); }
catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException)
{
    Console.Error.WriteLine($"{port} 포트를 열지 못했어요. 다른 프로그램이 이미 쓰고 있거나 Windows가 막아 둔 포트예요. 이 게임이 이미 켜져 있는지 확인하거나 --port 로 다른 포트를 지정해 주세요.");
    if (!Console.IsInputRedirected) { Console.Error.WriteLine("아무 키나 누르면 닫혀요."); Console.ReadKey(); }
    return 1;
}

var loop = new Thread(() => room.Loop(stop.Token)) { Name = "game", Priority = ThreadPriority.AboveNormal };
loop.Start();

var url = $"http://127.0.0.1:{port}/host#{room.HostKey}";
Console.WriteLine($"""
    ☕ 재난 커피 서버가 켜졌어요. 이 창을 닫으면 게임도 종료돼요.

    방장 화면: {url}
    (이 주소는 방장만 쓰는 비밀 주소예요. 다른 사람에게 보내지 마세요.)
    """);
if (!args.Contains("--no-browser"))
{
    // Edge 앱 창으로 열면 작업 표시줄에 게임 아이콘이 나온다. Edge가 없으면 기본 브라우저로 연다.
    if (!Open("msedge", $"--app={url}") && !Open(url)) Console.WriteLine("브라우저를 열지 못했어요. 위 주소를 직접 열어 주세요.");
}

Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
using var term = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGTERM, c => { c.Cancel = true; stop.Cancel(); });
// 창을 닫으면 Windows는 이 처리가 끝나는 즉시 프로그램을 없앤다. 종료 안내와 기록이 나갈 때까지 붙잡아 둔다.
using var told = new ManualResetEventSlim();
using var close = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGHUP, c => { c.Cancel = true; stop.Cancel(); told.Wait(3000); });
stop.Token.WaitHandle.WaitOne();
loop.Join(2000);
await Task.Delay(200);
told.Set();
await server.Stop();
return 0;
