using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using DisasterCoffee.Server;

Console.OutputEncoding = Encoding.UTF8;

static bool Open(string file, string arguments = "")
{
    try { Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Maximized }); return true; }
    catch (Exception e) when (e is System.ComponentModel.Win32Exception or PlatformNotSupportedException or FileNotFoundException) { return false; }
}

// 더블클릭이나 바로가기로 켰을 때 이유를 읽기도 전에 창이 닫히지 않게 한다.
static int Fail(string reason)
{
    Console.Error.WriteLine(reason);
    if (!Console.IsInputRedirected) { Console.Error.WriteLine("아무 키나 누르면 닫혀요."); Console.ReadKey(); }
    return 1;
}

string? Option(string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

if (args.Contains("--help"))
{
    Console.WriteLine("""
        WhoIsBuyingCoffee.exe [옵션]
          --port 8080          사용할 포트
          --data <폴더>        명단/기록 저장 폴더
          --cert <파일.pfx>    참가자용 HTTPS 인증서 (비밀번호는 환경변수 DISASTERCOFFEE_CERT_PASSWORD)
          --hostname <이름>    인증서에 적힌 사내 DNS 이름
          --no-browser         방장 화면을 자동으로 열지 않음
        """);
    return 0;
}

// 값을 빠뜨린 채 넘어가면 --cert를 준 줄 알고 암호화 없이 열게 된다.
if (args is [.., "--port" or "--data" or "--cert" or "--hostname"]) return Fail($"{args[^1]} 뒤에 값을 넣어 주세요.");
if (!int.TryParse(Option("--port") ?? "8080", out var port) || port is < 1 or > 65535) return Fail("포트 번호가 올바르지 않아요. 1~65535 사이의 숫자를 넣어 주세요.");
var data = Option("--data")?.Trim() is { Length: > 0 } folder ? Path.GetFullPath(folder)
    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DisasterCoffee");
X509Certificate2? cert = null;
if (Option("--cert") is { } file)
{
    if (!File.Exists(file)) return Fail($"인증서 파일을 찾지 못했어요: {file}");
    try { cert = X509CertificateLoader.LoadPkcs12FromFile(file, Environment.GetEnvironmentVariable("DISASTERCOFFEE_CERT_PASSWORD")); }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException)
    {
        return Fail($"인증서를 열지 못했어요. PFX 파일이 맞는지, 환경변수 DISASTERCOFFEE_CERT_PASSWORD의 비밀번호가 맞는지 확인해 주세요. ({e.Message})");
    }
    if (!cert.HasPrivateKey) return Fail("인증서에 개인 키가 들어 있지 않아요. 개인 키를 포함해 내보낸 PFX 파일을 지정해 주세요.");
}

using var storage = new Storage(data);
// 안내 창을 열어 둔 채 다시 켜도 되게 저장 폴더를 놓아주고, Windows가 키 저장소에 만들어 둔 개인 키 파일도 지운다.
int GiveUp(string reason)
{
    storage.Dispose();
    cert?.Dispose();
    return Fail(reason);
}
if (!storage.Acquire())
    return GiveUp("오늘 누가 쏴? 프로그램이 이미 켜져 있어요. 먼저 켠 검은 창을 확인해 주세요. 하나 더 켜려면 --port 와 --data 로 다른 포트와 다른 저장 폴더를 지정해 주세요.");
var room = new Room(storage);
room.Load();
using var stop = new CancellationTokenSource();
var server = new WebServer(room, port, cert, Option("--hostname")) { Shutdown = stop.Cancel };
try { await server.StartLocal(); }
catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException)
{
    return GiveUp($"{port} 포트를 열지 못했어요. 다른 프로그램이 이미 쓰고 있거나 Windows가 막아 둔 포트예요. 이 게임이 이미 켜져 있는지 확인하거나 --port 로 다른 포트를 지정해 주세요.");
}

var loop = new Thread(() => room.Loop(stop.Token)) { Name = "game", Priority = ThreadPriority.AboveNormal };
loop.Start();

var url = $"http://127.0.0.1:{port}/host#{room.HostKey}";
Console.WriteLine($"""
    ☕ 오늘 누가 쏴? 서버가 켜졌어요. 이 창을 닫으면 게임도 종료돼요.

    방장 화면: {url}
    (이 주소는 방장만 쓰는 비밀 주소예요. 다른 사람에게 보내지 마세요.)
    """);
if (!args.Contains("--no-browser"))
{
    // Edge 앱 창으로 열면 작업 표시줄에 게임 아이콘이 나온다. Edge가 없으면 기본 브라우저로 연다.
    var previous = HostWindow.OpenWindows().ToHashSet();
    if (Open("msedge", $"--start-maximized --app={url}")) _ = HostWindow.MaximizeNewAsync(previous, stop.Token);
    else if (!Open(url)) Console.WriteLine("브라우저를 열지 못했어요. 위 주소를 직접 열어 주세요.");
}

Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
using var term = PosixSignalRegistration.Create(PosixSignal.SIGTERM, c => { c.Cancel = true; stop.Cancel(); });
// 창을 닫으면 Windows는 이 처리가 끝나는 즉시, 늦어도 5초 뒤에 프로그램을 없앤다. 종료 안내와 기록이 나갈 때까지 붙잡아 둔다.
using var told = new ManualResetEventSlim();
using var close = PosixSignalRegistration.Create(PosixSignal.SIGHUP, c => { c.Cancel = true; stop.Cancel(); told.Wait(4500); });
stop.Token.WaitHandle.WaitOne();
loop.Join(2000);
var sent = Task.Delay(200);   // 종료 안내가 나갈 시간
storage.Dispose();
await sent;
cert?.Dispose();              // 개인 키 파일도 함께 지워진다
told.Set();
await server.Stop();
return 0;
