using System.Diagnostics;
using System.IO;
using BloxCode.Core;
using BloxCode.UI;
using BugHunt;

// Blox Code's part, in the live test: opens the pretend Roblox and leaves what it was asked.
if (Environment.GetEnvironmentVariable("CONTAS_ROLE") == "launcher")
{
    File.AppendAllText(Environment.GetEnvironmentVariable("CONTAS_ASKED")!, string.Join(" ", args) + "\n");
    string script = "Add-Type -AssemblyName System.Windows.Forms; $f = New-Object Windows.Forms.Form; $f.Text = 'Roblox'; $f.StartPosition = 'Manual'; $f.Left = 60; $f.Top = 60; $f.Width = 640; $f.Height = 420; $f.BackColor = 'SteelBlue'; $t = New-Object Windows.Forms.Timer; $t.Interval = 60000; $t.add_Tick({ $f.Close() }); $t.Start(); [Windows.Forms.Application]::Run($f)";
    Process.Start(new ProcessStartInfo(Environment.GetEnvironmentVariable("CONTAS_FAKE")!) { UseShellExecute = false, CreateNoWindow = true, ArgumentList = { "-NoProfile", "-EncodedCommand", Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script)) } });
    return 0;
}

string sandbox = Path.Combine(Path.GetTempPath(), "bloxcontas-testes-" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(sandbox);
Environment.SetEnvironmentVariable("BLOXCODE_LAYOUT", "xdg");
Environment.SetEnvironmentVariable("HOME", sandbox);
foreach (var v in new[] { "XDG_DATA_HOME", "XDG_CONFIG_HOME", "XDG_STATE_HOME", "XDG_CACHE_HOME" })
    Environment.SetEnvironmentVariable(v, null);
if (!Paths.Base.StartsWith(sandbox))
    throw new Exception("Not in the sandbox: " + Paths.Base);

int bugs = 0, ok = 0;
void Report(string id, string name, Exception? ex)
{
    if (ex is null) { ok++; Console.WriteLine($"ok    {id} {name}"); }
    else { bugs++; Console.WriteLine($"BUG   {id} {name}\n      -> {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains(".cs:"))}"); }
}
async Task Check(string id, string name, Func<Task> body)
{
    if (args.Length > 0 && !args.Any(id.StartsWith))
        return;
    try { await body(); Report(id, name, null); } catch (Exception ex) { Report(id, name, ex); }
}
void Expect(bool condition, string what) { if (!condition) throw new Exception(what); }
void Same<T>(T got, T wanted, string what) { if (!EqualityComparer<T>.Default.Equals(got, wanted)) throw new Exception($"{what}: {got}, not {wanted}"); }
string file = Path.Combine(Paths.StateDir, "Contas.json"), folders = Path.Combine(Paths.Base, "Accounts");
FakePc Pc()
{
    var pc = new FakePc();
    RobloxWindows.Pc = pc;
    RobloxWindows.HandleOf = pid => pid;
    RobloxWindows.StopWaiting();
    Directory.CreateDirectory(Paths.StateDir);
    File.Delete(file); File.Delete(file + ".damaged");
    Accounts.Load();
    return pc;
}
var now = DateTime.UtcNow;

if (args is ["--live"])
{
    Exception? problem = null;
    var ui = new Thread(() => { try { Live(); } catch (Exception ex) { problem = ex; } });
    ui.SetApartmentState(ApartmentState.STA);
    ui.Start();
    if (!ui.Join(100000)) problem ??= new Exception("it hung");
    Report("V1", "ao vivo: página do Roblox, botão Jogar, nome na janela, duas contas, fechar", problem);
    try { Directory.Delete(sandbox, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    Environment.Exit(bugs);
}

await Check("A1", "lista: guarda, corta textos, sobrevive a arquivo estragado e não aceita pasta inventada", async () =>
{
    Pc();
    var one = Accounts.Add("  Main \n account " + new string('x', 60), "a\r\nb", 99);
    Expect(one.Nickname.StartsWith("Main account x") && one.Nickname.Length <= Accounts.NicknameLength && one.Note == "a b" && one.Colour < Accounts.Colours.Length, one.Nickname);
    Same(Accounts.Add("   ", "", -5).Nickname.Length > 0, true, "empty name");
    Same(Accounts.Add(new string('a', Accounts.NicknameLength - 1) + "😀", "", 0).Nickname.Any(char.IsSurrogate), false, "half an emoji");
    Accounts.Load();
    Same(Accounts.All.Count, 3, "saved");
    foreach (string text in new[] { "", "{", "null", "{\"Accounts\":null,\"Windows\":[null]}", "{\"Accounts\":[null,{\"Id\":\"..\\\\..\\\\x\",\"Nickname\":\"bad\"},{\"Id\":null}]}" })
    {
        File.WriteAllText(file, text);
        Accounts.Load();
        Same(Accounts.All.Count, 0, text);
    }
    await Task.CompletedTask;
});
await Check("A2", "remover apaga só a pasta daquela conta; lista perdida nunca apaga as entradas", async () =>
{
    Pc();
    Account a = Accounts.Add("a", "", 0), b = Accounts.Add("b", "", 1);
    foreach (var x in new[] { a, b }) { Directory.CreateDirectory(Accounts.FolderOf(x)); File.WriteAllText(Path.Combine(Accounts.FolderOf(x), "f"), "1"); }
    Expect(await Accounts.RemoveAsync(a), "refused");
    Expect(!Directory.Exists(Accounts.FolderOf(a)) && File.Exists(Path.Combine(Accounts.FolderOf(b), "f")), "wrong folder");
    string left = Path.Combine(folders, new string('a', 32)), other = Path.Combine(folders, "mine");
    Directory.CreateDirectory(left); Directory.CreateDirectory(other);
    Accounts.DeleteLeftOvers();
    Expect(!Directory.Exists(left) && Directory.Exists(other) && Directory.Exists(Accounts.FolderOf(b)), "left overs");
    File.WriteAllText(file, "{broken");
    Accounts.Load();
    Accounts.DeleteLeftOvers();
    Expect(Directory.Exists(Accounts.FolderOf(b)), "signed out after a damaged list");
    File.Delete(file);
    Accounts.Load();
    Accounts.DeleteLeftOvers();
    Expect(Directory.Exists(Accounts.FolderOf(b)), "signed out after a lost list");
});
await Check("S1", "só páginas do Roblox, só o link do jogador", async () =>
{
    foreach (string good in new[] { "https://www.roblox.com/home", "https://roblox.com", "https://auth.roblox.com/x", "https://WWW.ROBLOX.COM/login" })
        Expect(RobloxSite.IsRoblox(good), good);
    foreach (string? bad in new[] { "http://www.roblox.com", "https://roblox.com.evil.com", "https://evilroblox.com", "https://www.roblox.com@evil.com", "https://user@www.roblox.com", "https://www.roblox.com:444/", "https://rоblox.com", "javascript:alert(1)", "data:text/html,x", "file:///C:/x", "about:blank", "", null })
        Expect(!RobloxSite.IsRoblox(bad), "accepted " + bad);
    Expect(RobloxSite.IsSignInElsewhere("https://accounts.google.com/o/oauth2") && RobloxSite.IsSignInElsewhere("https://appleid.apple.com/auth"), "Google or Apple");
    foreach (string bad in new[] { "http://accounts.google.com", "https://google.com", "https://accounts.google.com.evil.com", "https://x.accounts.google.com", "https://www.apple.com" })
        Expect(!RobloxSite.IsSignInElsewhere(bad) && !RobloxSite.IsRoblox(bad), bad);
    foreach (string good in new[] { "roblox-player:1+launchmode:play+gameinfo:abc+placelauncherurl:https%3A%2F%2Fx", "roblox://placeId=1" })
        Expect(RobloxSite.IsPlayLink(good), good);
    foreach (string? bad in new[] { "roblox-studio:1", "ms-settings:x", "calc.exe", "roblox-player:1\" -x", "roblox-player:1 -several", "roblox-player:1\n", null })
        Expect(!RobloxSite.IsPlayLink(bad), "accepted " + bad);
    Expect(!RobloxSite.IsWebPage("file:///C:/x") && !RobloxSite.IsWebPage("ms-settings:x") && RobloxSite.IsWebPage("https://x.com"), "web page");
    await Task.CompletedTask;
});
await Check("W1", "a janela que aparece é da conta que esperava; a do relógio e a de fora não", async () =>
{
    var pc = Pc();
    Account a = Accounts.Add("a", "", 0), b = Accounts.Add("b", "", 1);
    var stranger = pc.Start("RobloxPlayerBeta", now.AddMinutes(-9), window: true);
    RobloxWindows.Expect(a, now);
    Expect(RobloxWindows.Look(now) is [{ Account: null }] && RobloxWindows.Waiting == a, "stranger taken");
    var tray = pc.Start("RobloxPlayerBeta", now.AddSeconds(1));
    Same(RobloxWindows.Look(now).Count, 1, "tray counted");
    var first = pc.Start("RobloxPlayerBeta", now.AddSeconds(5), window: true);
    var seen = RobloxWindows.Look(now.AddSeconds(6));
    Expect(seen.Count == 2 && seen[1].Account == a && seen[0].Account is null && RobloxWindows.Waiting is null, "not a's");
    RobloxWindows.Expect(b, now);
    Expect(RobloxWindows.Look(now).All(w => w.Account != b), "b took a's");
    var second = pc.Start("RobloxPlayerBeta", now.AddSeconds(9), window: true);
    Same(string.Join(",", RobloxWindows.Look(now).Select(w => w.Account?.Nickname ?? "?")), "?,a,b", "order");
    // The app closes and opens again; and a number reused by another process isn't the same window.
    Accounts.Load();
    Same(string.Join(",", RobloxWindows.Look(now).Select(w => w.Account?.Nickname ?? "?")), "?,a,b", "after restart");
    pc.Running.Remove(first);
    pc.Running.Add(new FakePc.Proc { Entry = first.Entry with { StartedAt = now.AddMinutes(3) }, Window = true, Path = first.Path });
    Expect(RobloxWindows.Look(now).All(w => w.Account?.Nickname != "a"), "a number reused");
    await Task.CompletedTask;
});
await Check("W2", "se o Roblox não abrir, não espera para sempre", async () =>
{
    var pc = Pc();
    RobloxWindows.Expect(Accounts.Add("a", "", 0), now);
    RobloxWindows.Look(now.AddMinutes(5));
    Expect(RobloxWindows.Waiting is not null, "gave up while it could be updating");
    RobloxWindows.Look(now.AddMinutes(7));
    Expect(RobloxWindows.Waiting is null, "still waiting");
    pc.Start("RobloxPlayerBeta", now.AddMinutes(8), window: true);
    Expect(RobloxWindows.Look(now.AddMinutes(8)) is [{ Account: null }], "guessed");
    await Task.CompletedTask;
});
await Check("W3", "lado a lado: cobre a tela toda, sem sobrar nem sobrepor", async () =>
{
    for (int count = 1; count <= 8; count++)
    {
        var tiles = RobloxWindows.Tiles(count, 10, 20, 1367, 729);
        Same(tiles.Count, count, "count");
        Same(tiles.Sum(t => (long)t.Width * t.Height), 1367L * 729, $"area of {count}");
        Expect(tiles.All(t => t.X >= 10 && t.Y >= 20 && t.X + t.Width <= 1377 && t.Y + t.Height <= 749), "outside");
    }
    Same(RobloxWindows.Tiles(2, 0, 0, 1000, 500)[1], (500, 0, 500, 500), "two");
    Same(RobloxWindows.Tiles(0, 0, 0, 1, 1).Count, 0, "none");
    foreach (var (gb, limit) in new[] { (4, 1), (6, 1), (8, 2), (12, 4), (16, 6), (32, 8), (128, 8) })
        Same(RobloxWindows.Limit((long)gb << 30), limit, gb + " GB");
    Same(RobloxWindows.Limit((long)(7.8 * (1L << 30))), 2, "8 GB, as Windows counts them");
    await Task.CompletedTask;
});
await Check("W4", "fechar pede com jeito e depois encerra só aquela", async () =>
{
    var pc = Pc();
    var stuck = pc.Start("RobloxPlayerBeta", now, window: true); stuck.IgnoresClose = true;
    var other = pc.Start("RobloxPlayerBeta", now.AddSeconds(1), window: true);
    await RobloxWindows.CloseAsync(RobloxWindows.Look(now).Take(1).ToList(), TimeSpan.FromMilliseconds(300));
    Expect(stuck.AskedToClose == 1 && stuck.Ended == 1 && other.AskedToClose == 0 && pc.Running.Single() == other, "wrong one");
});
await Check("L1", "abrir: precisa do Blox Code para várias; link estranho não abre nada; textos em português", async () =>
{
    Pc();
    Same(RobloxWindows.Launch("roblox-player:1+x", true), LaunchResult.NeedsBloxCode, "several");
    Same(RobloxWindows.Launch("calc.exe", false), LaunchResult.Failed, "calc");
    Expect(RobloxWindows.Understands("1.18.0.0") && RobloxWindows.Understands("2.0") && !RobloxWindows.Understands("1.17.0.0") && !RobloxWindows.Understands(null) && !RobloxWindows.Understands(""), "version");
    L.Use(AppLanguage.Portuguese);
    foreach (var page in AppPages.All)
        Expect(L.T(page.Title) != page.Title, page.Title);
    Expect(RiskWindow.Start.Concat(RiskWindow.Several).All(t => !t.Contains("Roblox's")), "the warning is in English");
    await Task.CompletedTask;
});

Console.WriteLine($"\n{ok} ok, {bugs} bugs");
try { Directory.Delete(sandbox, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
return bugs;

void Live()
{
    if (Process.GetProcessesByName("RobloxPlayerBeta").Length > 0)
        throw new Exception("a real Roblox is open: not touching anything");
    string shell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), fake = Path.Combine(sandbox, "RobloxPlayerBeta.exe"), asked = Path.Combine(sandbox, "asked.txt"), shots = Environment.GetEnvironmentVariable("CONTAS_SHOTS") ?? sandbox;
    File.Copy(shell, fake);
    Environment.SetEnvironmentVariable("BLOXCONTAS_LAUNCHER", Environment.ProcessPath);
    Environment.SetEnvironmentVariable("CONTAS_ASKED", asked);
    Environment.SetEnvironmentVariable("CONTAS_ROLE", "launcher");
    Environment.SetEnvironmentVariable("CONTAS_FAKE", fake);
    Directory.CreateDirectory(Paths.Config); Directory.CreateDirectory(Paths.StateDir);
    File.WriteAllText(Paths.SettingsFile, "{\"Theme\":\"Light\",\"Style\":\"Manual\",\"Language\":\"Portuguese\",\"Animations\":false}");
    File.WriteAllText(file, $"{{\"UnderstoodAt\":\"2026-12-28T00:00:00\",\"Several\":true,\"Accounts\":[{{\"Id\":\"{new string('a', 32)}\",\"Nickname\":\"Principal\",\"Colour\":3}},{{\"Id\":\"{new string('b', 32)}\",\"Nickname\":\"Trocas\",\"Colour\":5,\"Note\":\"só para trocar itens\"}}]}}");
    Exception? failed = null;
    // The looks are in the app, not in this test.
    typeof(System.Windows.Application).GetField("_resourceAssembly", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.SetValue(null, typeof(BloxCode.App).Assembly);
    var app = new BloxCode.App();
    app.InitializeComponent();
    app.Dispatcher.InvokeAsync(async () =>
    {
        try { await Script(); } catch (Exception ex) { failed = ex; }
        finally
        {
            foreach (var p in Process.GetProcessesByName("RobloxPlayerBeta"))
                if (p.MainModule?.FileName == fake) p.Kill();
            app.Shutdown();
        }
    }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    app.Run();
    if (failed is not null)
        throw new Exception(failed.Message + "\n" + failed.StackTrace, failed);

    async Task Until(string what, Func<bool> done, int seconds = 25)
    {
        for (var clock = Stopwatch.StartNew(); !done(); await Task.Delay(200))
            if (clock.Elapsed.TotalSeconds > seconds)
                throw new Exception("never: " + what);
    }
    void Shot(string name, IntPtr window)
    {
        GetWindowRect(window, out var r);
        using var bitmap = new System.Drawing.Bitmap(r.Right - r.Left, r.Bottom - r.Top);
        using (var g = System.Drawing.Graphics.FromImage(bitmap)) { var dc = g.GetHdc(); PrintWindow(window, dc, 2); g.ReleaseHdc(dc); }
        bitmap.Save(Path.Combine(shots, name + ".png"));
    }
    async Task Script()
    {
        await Until("main window", () => app.MainWindow is MainWindow { IsVisible: true });
        var main = (MainWindow)app.MainWindow;
        foreach (var (account, count) in new[] { (Accounts.All[0], 1), (Accounts.All[1], 2) })
        {
            BrowserWindow.Open(main, account, isNew: true);
            var browser = app.Windows.OfType<BrowserWindow>().Single();
            var view = (Microsoft.Web.WebView2.Wpf.WebView2)browser.FindName("View");
            await Until("Roblox's page", () => view.IsVisible && view.CoreWebView2 is not null && RobloxSite.IsRoblox(view.CoreWebView2.Source), 40);
            if (count == 1)
            {
                await Task.Delay(3000);
                Console.WriteLine("      página: " + view.CoreWebView2.Source);
                Shot("contas-login", new System.Windows.Interop.WindowInteropHelper(browser).Handle);
                // Somewhere else: nothing happens.
                await view.CoreWebView2.ExecuteScriptAsync("location.href='https://example.com/'");
                await Task.Delay(1200);
                Expect(RobloxSite.IsRoblox(view.CoreWebView2.Source) && !File.Exists(asked), "it left Roblox");
            }
            // What the Play button does.
            await view.CoreWebView2.ExecuteScriptAsync($"location.href='roblox-player:1+launchmode:play+gameinfo:SECRET{count}+placelauncherurl:x'");
            await Until($"window {count}", () => Watch.Windows.Count == count && Watch.Windows[^1].Account == account);
            await Until("the page to close", () => !app.Windows.OfType<BrowserWindow>().Any(), 5);
        }
        var lines = File.ReadAllLines(asked);
        Expect(lines.Length == 2 && !lines[0].Contains("-several") && lines[1].EndsWith(" -several"), string.Join(" | ", lines));
        Expect(!Directory.EnumerateFiles(Paths.Logs).Any(f => { using var s = new StreamReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)); return s.ReadToEnd().Contains("SECRET"); }), "the link is in the log");
        RobloxWindows.Arrange(Watch.Windows);
        await Task.Delay(1500);
        var tags = app.Windows.OfType<NameTag>().ToList();
        Same(tags.Count, 2, "names");
        var places = Watch.Windows.Select(w => RobloxWindows.Inside(w.Handle)!.Value).ToList();
        Expect(Math.Abs(places[0].Right - places[1].Left) < 30 && places[0].Top == places[1].Top, $"not side by side: {places[0]} {places[1]}");
        for (int i = 0; i < 2; i++)
        {
            GetWindowRect(new System.Windows.Interop.WindowInteropHelper(tags[i]).Handle, out var t);
            Expect(places.Any(p => t.Left > p.Left && t.Right < p.Right && t.Top >= p.Top && t.Top < p.Top + 20), "a name out of its window");
        }
        RobloxWindows.Show(Watch.Windows[1]);
        await Task.Delay(700);
        using (var screen = new System.Drawing.Bitmap(places[1].Right - places[0].Left, 240))
        {
            using (var g = System.Drawing.Graphics.FromImage(screen)) g.CopyFromScreen(places[0].Left, places[0].Top, 0, 0, screen.Size);
            screen.Save(Path.Combine(shots, "contas-lado.png"));
        }
        foreach (var page in new[] { "Accounts", "Open" }) { main.Navigate(page); await Task.Delay(400); Shot("contas-" + page, new System.Windows.Interop.WindowInteropHelper(main).Handle); }
        await RobloxWindows.CloseAsync(Watch.Windows, TimeSpan.FromSeconds(4));
        await Until("everything closed", () => Watch.Windows.Count == 0 && !app.Windows.OfType<NameTag>().Any(), 6);
        // Another program, in a page of its own: the browser takes only one of these until somebody clicks.
        BrowserWindow.Open(main, Accounts.All[0]);
        var last = app.Windows.OfType<BrowserWindow>().Single();
        var page2 = (Microsoft.Web.WebView2.Wpf.WebView2)last.FindName("View");
        await Until("the page again", () => page2.IsVisible && page2.CoreWebView2 is not null, 40);
        await page2.CoreWebView2.ExecuteScriptAsync("location.href='roblox-studio:1+x'");
        await Task.Delay(1500);
        Same(File.ReadAllLines(asked).Length, 2, "asked for Studio");
        BrowserWindow.CloseFor(Accounts.All[0]);
        Expect(await Accounts.RemoveAsync(Accounts.All[0]), "the browser still holds the folder");
    }
}

[System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool PrintWindow(IntPtr window, IntPtr dc, uint how);
[System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Edges edges);
struct Edges { public int Left, Top, Right, Bottom; }
