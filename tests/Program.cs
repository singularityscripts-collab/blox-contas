using System.Diagnostics;
using System.IO;
using BloxCode.Core;
using BloxCode.UI;
using BugHunt;

// Blox Code's part, in the live test: opens the pretend Roblox and leaves what it was asked.
if (Environment.GetEnvironmentVariable("CONTAS_ROLE") == "launcher")
{
    File.AppendAllText(Environment.GetEnvironmentVariable("CONTAS_ASKED")!, string.Join(" ", args) + "\n");
    if (Environment.GetEnvironmentVariable("CONTAS_FAKE") is null)
        return 0;
    string script = "Add-Type -AssemblyName System.Windows.Forms; $f = New-Object Windows.Forms.Form; $f.Text = 'Roblox'; $f.StartPosition = 'Manual'; $f.Left = 60; $f.Top = 60; $f.Width = 640; $f.Height = 420; $f.BackColor = 'SteelBlue'; $t = New-Object Windows.Forms.Timer; $t.Interval = 60000; $t.add_Tick({ $f.Close() }); $t.Start(); [Windows.Forms.Application]::Run($f)";
    Process.Start(new ProcessStartInfo(Environment.GetEnvironmentVariable("CONTAS_FAKE")!) { UseShellExecute = false, CreateNoWindow = true, ArgumentList = { "-NoProfile", "-EncodedCommand", Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script)) } });
    return 0;
}

if (!args.Contains("--live") && Desk.Again(args) is { } ended)
    return ended;

string sandbox = Path.Combine(Path.GetTempPath(), "bloxcontas-testes-" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(sandbox);
Environment.SetEnvironmentVariable("BLOXCODE_LAYOUT", "xdg");
Environment.SetEnvironmentVariable("HOME", sandbox);
Environment.SetEnvironmentVariable("BLOXCODE_ROBLOX_LOGS", Path.Combine(sandbox, "rlogs"));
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
    RobloxWindows.NoticeOf = _ => null;
    RobloxWindows.StopWaiting();
    Directory.CreateDirectory(Paths.StateDir);
    File.Delete(file); File.Delete(file + ".damaged"); File.Delete(file + ".bak");
    Accounts.Load();
    return pc;
}
var now = DateTime.UtcNow;
System.Windows.Threading.Dispatcher? screen = null;

if (args is ["--live"])
{
    Exception? problem = null;
    var ui = new Thread(() => { try { Live(); } catch (Exception ex) { problem = ex; } });
    ui.SetApartmentState(ApartmentState.STA);
    ui.Start();
    if (!ui.Join(300000)) problem ??= new Exception("it hung");
    Report("V1", "ao vivo: página do Roblox, botão Jogar, nome na janela, duas contas, fechar", problem);
    for (int i = 0; i < 8 && Directory.Exists(sandbox); i++)   // The browser takes a moment to let go; the log, and the pretend Roblox, stay until this ends.
        try { Directory.Delete(sandbox, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(500); }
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
        File.Delete(file + ".bak");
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
    // The app closed while the browser still held a removed one: the next start finishes it, and touches nothing else.
    var c = Accounts.Add("c", "", 2);
    string left = Accounts.FolderOf(c), other = Path.Combine(folders, "mine"), unknown = Path.Combine(folders, new string('a', 32));
    foreach (string folder in new[] { left, other, unknown }) Directory.CreateDirectory(folder);
    using (File.Create(Path.Combine(left, "held")))
    {
        var removing = Accounts.RemoveAsync(c);
        await Task.Delay(300);
        Expect(!removing.IsCompleted && Accounts.Find(c.Id) is null, "removed while it is held");
        Accounts.Load();
        Same(Accounts.BringBack(), 0, "a removed one came back");
    }
    await Accounts.DeleteLeftOversAsync();
    Expect(!Directory.Exists(left) && Accounts.Data.Removed.Count == 0 && Directory.Exists(other) && Directory.Exists(unknown) && Directory.Exists(Accounts.FolderOf(b)), "left overs");
    File.WriteAllText(file, "{broken");
    Accounts.Load();
    await Accounts.DeleteLeftOversAsync();
    Expect(Directory.Exists(Accounts.FolderOf(b)), "signed out after a damaged list");
    File.Delete(file);
    Accounts.Load();
    await Accounts.DeleteLeftOversAsync();
    Expect(Directory.Exists(Accounts.FolderOf(b)), "signed out after a lost list");
});
await Check("A4", "lista presa por outro programa: nada é gravado por cima dela; desinstalar apaga as entradas", async () =>
{
    Pc();
    var a = Accounts.Add("a", "", 0);
    Directory.CreateDirectory(Path.Combine(Accounts.FolderOf(a), "EBWebView"));
    string before = File.ReadAllText(file);
    using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
    {
        Accounts.Load();
        Expect(Accounts.Locked && !Accounts.Save() && !Accounts.Saved && Accounts.BringBack() == 0, "not noticed");
    }
    Same(File.ReadAllText(file), before, "written over");
    Accounts.Load();
    Expect(!Accounts.Locked && Accounts.All.Count == 1 && Accounts.Save(), "after it is free");
    Expect(Accounts.DeleteAll() && !Directory.Exists(folders), "uninstall");
    await Task.CompletedTask;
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
    Same(RobloxSite.Secured("http://www.roblox.com/games/1/x?a=1&b=%20#c"), "https://www.roblox.com/games/1/x?a=1&b=%20#c", "an old link");
    foreach (string bad in new[] { "http://roblox.com.evil.com/", "http://user@www.roblox.com/", "http://www.roblox.com:81/", "https://www.roblox.com/", "ftp://www.roblox.com/", "" })
        Same(RobloxSite.Secured(bad), null, bad);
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
await Check("W12", "falta o Roblox: só diz isso quando nada neste PC abre o jogo", async () =>
{
    using var key = PrivateRegistry.Open(Path.Combine(sandbox, "classes.dat"));
    bool Has() => RobloxWindows.HasPlayerIn(key, key);
    Expect(!Has(), "nothing there");
    string exe = Path.Combine(sandbox, "Roblox Player.exe");
    using (var command = key.CreateSubKey(@"roblox-player\shell\open\command"))
    {
        foreach (string line in new[] { $"\"{exe}\" %1", $"{exe} %1", exe })
        {
            command.SetValue("", line);
            File.Delete(exe);
            Expect(!Has(), "left behind by one that was deleted: " + line);
            File.WriteAllText(exe, "");
            Expect(Has(), line);
        }
        command.SetValue("", "roblox %1");
        Expect(Has(), "in doubt, it is there");
        command.SetValue("", "");
        Expect(!Has(), "empty");
    }
    using (var choice = key.CreateSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\roblox-player\UserChoice"))
        choice.SetValue("ProgId", "AppXabc");
    Expect(Has(), "an app of the Store");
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
await Check("A3", "lista perdida ou estragada: o aviso volta, as entradas ficam e as contas voltam para a lista", async () =>
{
    foreach (string? text in new[] { null, "{broken", "null" })
    {
        Pc();
        var a = Accounts.Add("a", "", 0);
        string signIn = Path.Combine(Accounts.FolderOf(a), "EBWebView");
        Directory.CreateDirectory(signIn);
        if (text is null) File.Delete(file); else File.WriteAllText(file, text);
        File.Delete(file + ".bak");
        Accounts.Load();
        // What the first window does: the person reads the warning again, and that is saved.
        Accounts.Data.UnderstoodAt = DateTime.Now;
        Accounts.Save();
        await Accounts.DeleteLeftOversAsync();
        File.Delete(file + ".damaged");
        Accounts.Load();
        Same(Accounts.All.Count, 0, "from nowhere");
        await Accounts.DeleteLeftOversAsync();
        Expect(Directory.Exists(signIn), "signed out after " + (text ?? "a lost list"));
        Same(Accounts.Recovered, Recovery.None, "said before");
        Same(Accounts.BringBack(), 1, "back on the list");
        Same(Accounts.Recovered, Recovery.SignIns, "not said");
        Accounts.Load();
        Expect(Accounts.All is [{ Nickname.Length: > 0 }] && Accounts.All[0].Id == a.Id && Accounts.BringBack() == 0, "the one that was there");
        // Removed for real: gone, and never back.
        Expect(await Accounts.RemoveAsync(Accounts.All[0]) && !Directory.Exists(Accounts.FolderOf(a)) && Accounts.BringBack() == 0 && Accounts.Data.Removed.Count == 0, "removed");
        Directory.CreateDirectory(folders);
        Directory.Delete(folders, true);
    }
    await Task.CompletedTask;
});
await Check("A5", "lista perdida ou estragada: a cópia devolve nomes, notas e contas removidas, e o aviso volta", async () =>
{
    foreach (string? text in new[] { null, "{broken", "null", "\0\0\0\0", "[]" })
    {
        Pc();
        Accounts.Data.UnderstoodAt = DateTime.Now;
        Accounts.Data.Several = true;
        Account a = Accounts.Add("Principal", "nota", 3), b = Accounts.Add("Trocas", "", 5);
        Directory.CreateDirectory(Path.Combine(Accounts.FolderOf(a), "EBWebView"));
        if (text is null) File.Delete(file); else File.WriteAllText(file, text);
        Accounts.Load();
        Expect(Accounts.All is [{ Nickname: "Principal", Note: "nota", Colour: 3 }, { Nickname: "Trocas" }] && Accounts.BringBack() == 0, "names lost: " + text);
        Expect(Accounts.Data is { UnderstoodAt: null, Several: false }, "the warning didn't come back");
        Same(Accounts.Recovered, Recovery.Copy, "not said");
        Accounts.Save(); Accounts.Load();
        Same(Accounts.Recovered, Recovery.None, "said for ever");
        await Accounts.RemoveAsync(Accounts.All[1]);
        File.Delete(file);
        Accounts.Load();
        Expect(Accounts.All is [{ Nickname: "Principal" }] && !File.ReadAllText(file + ".bak").Contains("Trocas"), "a removed one stays in the copy");
        // The copy is there but can't be read: not an empty list.
        using (new FileStream(file + ".bak", FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Accounts.Load();
            Expect(Accounts.Locked && !Accounts.Save(), "taken for empty");
        }
        Accounts.Load();
        Expect(!Accounts.Locked && Accounts.All.Count == 1, "after it is free");
        Directory.Delete(folders, true);
    }
});
await Check("A6", "arquivo aberto por outro programa: a lista é lida mesmo assim, e a gravação espera um instante", async () =>
{
    Pc();
    Accounts.Add("a", "", 0);
    // Open to write, but letting others read, as a backup or an editor does.
    using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
    {
        Accounts.Load();
        Expect(!Accounts.Locked && Accounts.All.Count == 1, $"locked {Accounts.Locked}, {Accounts.All.Count} accounts");
    }
    var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
    var free = Task.Run(async () => { await Task.Delay(120); held.Dispose(); });
    Accounts.Add("b", "", 1);
    Expect(Accounts.Saved && File.ReadAllText(file).Contains("\"b\""), "not saved");
    await free;
    // The settings that couldn't be read are never written over by those the app comes with.
    Directory.CreateDirectory(Paths.Config);
    File.WriteAllText(Paths.SettingsFile, "{\"Style\":\"Fase\"}");
    using (new FileStream(Paths.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.None))
        Store.Load();
    Expect(Store.SettingsHeld, "settings");
    Store.Load();
    Expect(!Store.SettingsHeld && Store.Settings.Style == AppStyle.Fase, "settings after");
    File.Delete(Paths.SettingsFile);
    Store.Load();
});
await Check("A7", "pasta das entradas num disco que não está ligado: o programa abre; ajuste mexido sem ler o arquivo não apaga os outros", async () =>
{
    Pc();
    if (Directory.Exists(folders)) Directory.Delete(folders, true);
    // Moved to another drive by the person, with a link left in its place.
    string away = Path.Combine(sandbox, "away");
    Directory.CreateDirectory(away);
    using (var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{folders}\" \"{away}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!) p.WaitForExit();
    Directory.Delete(away);
    try { Same(Accounts.BringBack(), 0, "from nowhere"); }
    finally { Directory.Delete(folders); }

    File.WriteAllText(Paths.SettingsFile, "{\"Style\":\"Fase\",\"Language\":\"Portuguese\"}");
    using (new FileStream(Paths.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.None))
        Store.Load();
    Store.Settings.Animations = false;   // A switch of the settings page, which saves at once.
    Expect(!Store.SaveSettings() && File.ReadAllText(Paths.SettingsFile).Contains("Fase"), "the look and the language were written over");
    File.Delete(Paths.SettingsFile);
    Store.Load();
    await Task.CompletedTask;
});
await Check("W10", "o Roblox demora para baixar a atualização: enquanto o instalador trabalha, a espera continua", async () =>
{
    var pc = Pc();
    var a = Accounts.Add("a", "", 0);
    RobloxWindows.Expect(a, now);
    var installer = pc.Start("RobloxPlayerInstaller", now.AddSeconds(5), window: true);
    RobloxWindows.Look(now.AddMinutes(9));
    Same(RobloxWindows.Waiting, a, "gave up while it was updating");
    pc.Running.Remove(installer);
    pc.Start("RobloxPlayerBeta", now.AddMinutes(10), window: true);
    Same(RobloxWindows.Look(now.AddMinutes(10))[0].Account, a, "after a slow update");
    await Task.CompletedTask;
});
await Check("W5", "o jogo fica um instante sem janela (a de abertura fecha antes da outra) e continua da mesma conta", async () =>
{
    var pc = Pc();
    var a = Accounts.Add("a", "", 0);
    RobloxWindows.Expect(a, now);
    var game = pc.Start("RobloxPlayerBeta", now.AddSeconds(1), window: true);
    Same(RobloxWindows.Look(now.AddSeconds(2))[0].Account, a, "opening");
    game.Window = false;
    Same(RobloxWindows.Look(now.AddSeconds(3)).Count, 0, "without a window");
    game.Window = true;
    Same(RobloxWindows.Look(now.AddSeconds(5))[0].Account, a, "the game's window");
    // Closed with the X, it stays by the clock, and somebody opens it again for another account much later.
    game.Window = false;
    RobloxWindows.Look(now.AddSeconds(10)); RobloxWindows.Look(now.AddSeconds(40));
    game.Window = true;
    Same(RobloxWindows.Look(now.AddSeconds(41))[0].Account, null, "from the clock");
    await Task.CompletedTask;
});
await Check("W6", "o Roblox que fecha para se atualizar volta com o nome da conta", async () =>
{
    var pc = Pc();
    var a = Accounts.Add("a", "", 0);
    RobloxWindows.Expect(a, now);
    var old = pc.Start("RobloxPlayerBeta", now.AddSeconds(1), window: true);
    Same(RobloxWindows.Look(now.AddSeconds(2))[0].Account, a, "opening");
    pc.Running.Remove(old);
    var installer = pc.Start("RobloxPlayerInstaller", now.AddSeconds(6), window: true);
    RobloxWindows.Look(now.AddSeconds(7));
    pc.Running.Remove(installer);
    pc.Start("RobloxPlayerBeta", now.AddSeconds(50), window: true);
    Same(RobloxWindows.Look(now.AddSeconds(51))[0].Account, a, "after the update");
    // Closed by the person: the next one, from elsewhere, is nobody's.
    pc.Running.Clear();
    RobloxWindows.Look(now.AddSeconds(60));
    Expect(RobloxWindows.Waiting is null, "waits after a plain close");
    pc.Start("RobloxPlayerBeta", now.AddSeconds(70), window: true);
    Same(RobloxWindows.Look(now.AddSeconds(71))[0].Account, null, "from elsewhere");
    await Task.CompletedTask;
});
await Check("W7", "conta removida enquanto o Roblox dela abre: a próxima janela não é de ninguém e a próxima conta pode jogar", async () =>
{
    var pc = Pc();
    Account a = Accounts.Add("a", "", 0), b = Accounts.Add("b", "", 1);
    RobloxWindows.Expect(a, now);
    await Accounts.RemoveAsync(a);
    Expect(RobloxWindows.Waiting is null, "still waiting for an account that is gone");
    Same(b.LastOpened, null, "b was never opened");
    RobloxWindows.Expect(b, now);
    Same(b.LastOpened, null, "opened before its window");
    pc.Start("RobloxPlayerBeta", now.AddSeconds(1), window: true);
    Same(RobloxWindows.Look(now.AddSeconds(2))[0].Account, b, "b's");
    Expect(b.LastOpened is not null, "when it opened");
});
await Check("W8", "o Windows não respondeu: ninguém ganha a janela de outro", async () =>
{
    var pc = Pc();
    var a = Accounts.Add("a", "", 0);
    pc.Start("RobloxPlayerBeta", now.AddMinutes(-9));   // By the clock, without a window.
    RobloxWindows.Expect(a, now);
    pc.WindowsUnknown = true;
    RobloxWindows.Look(now.AddSeconds(1));
    pc.WindowsUnknown = false;
    Same(RobloxWindows.Waiting, a, "gave a's name to the one by the clock");
    await Task.CompletedTask;
});
await Check("W9", "uma olhada começada antes de clicar em Jogar não dá nome a ninguém; fechar avisa quando não deu", async () =>
{
    var pc = Pc();
    var a = Accounts.Add("a", "", 0);
    var stranger = pc.Start("RobloxPlayerBeta", now, window: true);
    var old = RobloxWindows.See();
    pc.Running.Remove(stranger);
    RobloxWindows.Expect(a, now.AddSeconds(1));
    RobloxWindows.Settle(old, now.AddSeconds(2));
    Same(RobloxWindows.Waiting, a, "took one that had already closed");
    var stuck = pc.Start("RobloxPlayerBeta", now.AddSeconds(3), window: true);
    stuck.IgnoresClose = stuck.Refuses = true;
    var open = RobloxWindows.Look(now.AddSeconds(4));
    Expect(!await RobloxWindows.CloseAsync(open, TimeSpan.FromMilliseconds(200)), "said it closed");
    stuck.Refuses = false;
    Expect(await RobloxWindows.CloseAsync(open, TimeSpan.FromMilliseconds(200)) && pc.Running.Count == 0, "the second time");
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
await Check("W11", "um aviso de erro não é o jogo: a conta não fica como jogando, e o texto chega", async () =>
{
    var pc = Pc();
    var a = Accounts.Add("a", "", 0);
    RobloxWindows.Expect(a, now);
    var refused = pc.Start("RobloxPlayerBeta", now.AddSeconds(3), window: true);
    RobloxWindows.NoticeOf = pid => pid == refused.Entry.Pid ? "Erro 403" : null;
    var open = RobloxWindows.Look(now.AddSeconds(4));
    Expect(open is [{ Notice: "Erro 403" }] && open[0].Account == a && RobloxWindows.Waiting is null, "the box");
    Expect(a.LastOpened is null, "counted as opened");
    pc.Running.Remove(refused);
    Same(RobloxWindows.Look(now.AddSeconds(9)).Count, 0, "answered");
    RobloxWindows.Expect(a, now.AddSeconds(10));
    pc.Start("RobloxPlayerBeta", now.AddSeconds(12), window: true);
    Expect(RobloxWindows.Look(now.AddSeconds(13)) is [{ Notice: null }] && a.LastOpened is not null, "the second time");
    await Task.CompletedTask;
});
await Check("B1", "o aviso de erro de verdade do Windows é lido; uma janela comum não é aviso", async () =>
{
    RobloxWindows.HandleOf = null!; RobloxWindows.NoticeOf = null!;
    var box = (Func<int, string?>)Delegate.CreateDelegate(typeof(Func<int, string?>), typeof(RobloxWindows).GetMethod("BoxOf", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!);
    Process Run(string script) => Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe")) { UseShellExecute = false, CreateNoWindow = true, ArgumentList = { "-NoProfile", "-EncodedCommand", Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes("Add-Type -AssemblyName System.Windows.Forms; " + script)) } })!;
    using var error = Run("[void][Windows.Forms.MessageBox]::Show(\"Código do erro: 403`n`nOcorreu um erro.\", 'Erro de autenticação')");
    using var game = Run("$f = New-Object Windows.Forms.Form; $f.Text = 'Roblox'; [Windows.Forms.Application]::Run($f)");
    try
    {
        string? said = null;
        for (int i = 0; i < 100 && (said = box(error.Id)) is null; i++) await Task.Delay(200);
        Same(said, "Erro de autenticação Código do erro: 403 Ocorreu um erro.", "the words");
        for (int i = 0; i < 100; i++) { game.Refresh(); if (game.MainWindowHandle != IntPtr.Zero) break; await Task.Delay(200); }
        Expect(game.MainWindowHandle != IntPtr.Zero && box(game.Id) is null, "a window is a box");
    }
    finally { error.Kill(); game.Kill(); }
});
await Check("B2", "a etiqueta some enquanto a janela é arrastada e volta no lugar certo", async () =>
{
    await OnUi(Tag);
});
await Check("K1", "aparência vinda do Blox Code: a da Virada, que só ele tem, vira a Fase, e a janela abre inteira", async () =>
{
    string theirs = Path.Combine(sandbox, "theirs.json");
    File.WriteAllText(theirs, "{\"Style\":\"Virada\",\"Theme\":\"Dark\"}");
    Store.TakeLookFromBloxCode(theirs);
    Expect(Store.Settings is { Style: AppStyle.Fase, Theme: AppTheme.Dark }, "taken as " + Store.Settings.Style);
    // Who opened an earlier version already has it in the app's own file.
    Directory.CreateDirectory(Paths.Config);
    File.WriteAllText(Paths.SettingsFile, "{\"Style\":\"Virada\"}");
    Store.Load();
    Same(Store.Settings.Style, AppStyle.Fase, "read as");
    File.Delete(Paths.SettingsFile);
    Store.Load();
    await Task.CompletedTask;
});
await Check("W13", "o instalador termina e o jogo leva uns segundos para aparecer: a espera não acaba no meio", async () =>
{
    var pc = Pc();
    var a = Accounts.Add("a", "", 0);
    RobloxWindows.Expect(a, now);
    var installer = pc.Start("RobloxPlayerInstaller", now.AddSeconds(5), window: true);
    RobloxWindows.Look(now.AddMinutes(8));
    pc.Running.Remove(installer);
    RobloxWindows.Look(now.AddMinutes(8).AddSeconds(1));
    Same(RobloxWindows.Waiting, a, "gave up between the installer and the game");
    pc.Start("RobloxPlayerBeta", now.AddMinutes(8).AddSeconds(6), window: true);
    Same(RobloxWindows.Look(now.AddMinutes(8).AddSeconds(7))[0].Account, a, "after the update");
    // With nobody updating any more, it still ends.
    RobloxWindows.Expect(a, now);
    pc.Running.Clear();
    RobloxWindows.Look(now.AddMinutes(7));
    Same(RobloxWindows.Waiting, null, "waits for ever");
    await Task.CompletedTask;
});
await Check("W14", "o Blox Code baixando o Roblox numa internet lenta: a espera continua; um aberto antes, ou esquecido aberto, não conta", async () =>
{
    var pc = Pc();
    var a = Accounts.Add("a", "", 0);
    pc.Start("BloxCode", now.AddMinutes(-30), window: true);
    RobloxWindows.Expect(a, now);
    RobloxWindows.Look(now.AddMinutes(7));
    Same(RobloxWindows.Waiting, null, "waits for one that was open before");
    RobloxWindows.Expect(a, now);
    pc.Start("BloxCode", now.AddSeconds(1), window: true);
    RobloxWindows.Look(now.AddMinutes(12));
    Same(RobloxWindows.Waiting, a, "gave up while it was downloading");
    pc.Start("RobloxPlayerBeta", now.AddMinutes(13), window: true);
    Same(RobloxWindows.Look(now.AddMinutes(13))[0].Account, a, "after a slow download");
    pc.Running.RemoveAll(p => p.Entry.Name == "RobloxPlayerBeta");
    RobloxWindows.Look(now.AddMinutes(13).AddSeconds(5));
    Same(RobloxWindows.Waiting, null, "a game closed soon after opening isn't an update");
    RobloxWindows.Expect(a, now);
    RobloxWindows.Look(now.AddMinutes(50));
    Same(RobloxWindows.Waiting, null, "waits for ever");
    await Task.CompletedTask;
});
await Check("U1", "lado a lado não estica o aviso de erro do Roblox: só arruma jogos", async () =>
{
    var pc = Pc();
    pc.Start("RobloxPlayerBeta", now, window: true);
    var refused = pc.Start("RobloxPlayerBeta", now.AddSeconds(1), window: true);
    RobloxWindows.NoticeOf = pid => pid == refused.Entry.Pid ? "Erro 403" : null;
    bool? arrange = null, close = null;
    await OnUi(() =>
    {
        _ = Watch.LookAsync(); Pump(300);
        var page = new BloxCode.UI.Pages.OpenPage(new MainWindow("Open"));
        arrange = ((System.Windows.Controls.Button)page.FindName("ArrangeButton")).IsEnabled;
        close = ((System.Windows.Controls.Button)page.FindName("CloseAllButton")).IsEnabled;
    });
    Same(arrange, false, "one game and one box");
    Same(close, true, "both can be closed");
    pc.Start("RobloxPlayerBeta", now.AddSeconds(2), window: true);
    await OnUi(() =>
    {
        _ = Watch.LookAsync(); Pump(300);
        arrange = ((System.Windows.Controls.Button)new BloxCode.UI.Pages.OpenPage(new MainWindow("Open")).FindName("ArrangeButton")).IsEnabled;
    });
    Same(arrange, true, "two games");
});
await Check("B3", "reaberto enquanto o outro ainda fecha: lê a lista que o outro gravou por último, e não a apaga", async () =>
{
    Pc();
    var a = Accounts.Add("a", "", 0);
    Accounts.Data.UnderstoodAt = DateTime.Now;
    string gone = new('c', 32);
    Accounts.Data.Removed.Add(gone);   // Something to finish, so that it writes the list as soon as it starts.
    Directory.CreateDirectory(Path.Combine(folders, gone));
    Accounts.Save();
    string id = typeof(BloxCode.App).Assembly.GetName().Name!, config = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Paths.Config.ToLowerInvariant())))[..12];
    // Held by a thread of its own, as only the one that took it can give it back.
    using var close = new ManualResetEventSlim();
    var held = new TaskCompletionSource<bool>();
    var closing = new Thread(() =>
    {
        using var only = new Mutex(true, $"{id}-{config}", out bool mine);
        held.SetResult(mine);
        close.Wait();
        if (mine) only.ReleaseMutex();
    }) { IsBackground = true };
    closing.Start();
    Expect(await held.Task, "another copy has it");
    using var second = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, id + ".exe"), "-noupdate") { UseShellExecute = false })!;
    try
    {
        // Its log says when it has read everything; the one that is closing writes after that.
        for (int i = 0; i < 100 && !(Directory.Exists(Paths.Logs) && Directory.EnumerateFiles(Paths.Logs, $"*_{second.Id}.log").Any()); i++) await Task.Delay(100);
        await Task.Delay(2000);
        Accounts.Add("b", "", 1);
        close.Set();
        string text = "";
        for (int i = 0; i < 200 && (text.Length == 0 || text.Contains(gone)); i++)
        {
            await Task.Delay(100);
            try { text = File.ReadAllText(file); } catch (IOException) { }   // Being written just now.
        }
        Expect(!text.Contains(gone), "it never started");
        Expect(text.Contains(a.Id) && text.Contains("\"b\""), "the last change was lost");
    }
    finally { second.Kill(); second.WaitForExit(5000); }
});


await Check("N1", "página da conta, com um Roblox de mentira: entrada vencida, erro 429, sem internet, Jogar, link fora do registro", async () =>
{
    var pc = Pc();
    RobloxWindows.HasPlayer = () => true;
    string asked = Path.Combine(sandbox, "asked.txt");
    Environment.SetEnvironmentVariable("BLOXCONTAS_LAUNCHER", Environment.ProcessPath);
    Environment.SetEnvironmentVariable("CONTAS_ROLE", "launcher");
    Environment.SetEnvironmentVariable("CONTAS_ASKED", asked);
    L.Use(AppLanguage.English);
    Logger.Initialize();
    using var site = new FakeRoblox();
    Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", site.Arguments);
    var a = Accounts.Add("Ana", "", 0);
    bool signedIn = false;
    int status = 200;
    site.Answer = path => status != 200 ? (status, null, "<h1>error</h1>")
        : path == "/home" && !signedIn ? (302, "/login?returnUrl=%2Fhome", "") : (200, null, $"<title>t</title><h1>{path}</h1>");
    BrowserWindow? window = null;
    string Said() => ((System.Windows.Controls.TextBlock)window!.FindName("MessageText")).Text;
    async Task Until(string what, Func<bool> done)
    {
        bool yes = false;
        for (int i = 0; i < 150 && !yes; i++)
        {
            await OnUi(() => yes = done());
            if (!yes) await Task.Delay(200);
        }
        string now = "";
        if (!yes) await OnUi(() => now = Said());
        Expect(yes, $"never: {what}. It says: \"{now}\", asked {string.Join(' ', site.Asked)}");
    }
    void Click(string method) => typeof(BrowserWindow).GetMethod(method, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(window, new object?[] { window, null });
    await OnUi(() =>
    {
        var main = new MainWindow("Accounts") { ShowActivated = false };
        main.Show();
        Watch.Start();
        BrowserWindow.Open(main, a);
        window = screen!.Thread == Thread.CurrentThread ? System.Windows.Application.Current.Windows.OfType<BrowserWindow>().Single() : null;
    });
    await Until("whose sign-in ended is told so", () => Said().Contains("isn't signed in"));
    signedIn = true;
    await OnUi(() => ((Microsoft.Web.WebView2.Wpf.WebView2)window!.FindName("View")).CoreWebView2.Navigate(RobloxSite.Home));
    await Until("what to do next", () => Said().StartsWith("Choose a game"));
    status = 429;
    await OnUi(() => Click("OnReload"));
    await Until("a pause asked by Roblox", () => Said().Contains("429"));
    status = 200;
    // By itself, as the browser does when the internet comes back.
    await OnUi(() => ((Microsoft.Web.WebView2.Wpf.WebView2)window!.FindName("View")).CoreWebView2.Reload());
    await Until("the page back", () => Said().StartsWith("Choose a game"));
    await OnUi(() => ((Microsoft.Web.WebView2.Wpf.WebView2)window!.FindName("View")).CoreWebView2.Navigate("https://web.roblox.com/"));   // Roblox's too, but nowhere to be found here.
    await Until("no internet", () => Said().Contains("didn't answer"));
    // The Play button's link, as the page makes it after a click.
    await OnUi(() => _ = (Task)typeof(BrowserWindow).GetMethod("PlayAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(window, new object[] { "roblox-player:1+launchmode:play+gameinfo:SECRET1+placelauncherurl:x", true })!);
    await Until("opening", () => Said().StartsWith("Opening Roblox as Ana"));
    for (int i = 0; i < 50 && !File.Exists(asked); i++) await Task.Delay(200);
    Expect(File.ReadAllText(asked).Contains("SECRET1"), "the link didn't arrive");
    pc.Start("RobloxPlayerBeta", DateTime.UtcNow, window: true);
    bool gone = false;
    for (int i = 0; i < 50 && !gone; i++) { await Task.Delay(200); await OnUi(() => gone = !System.Windows.Application.Current.Windows.OfType<BrowserWindow>().Any()); }
    Expect(gone, "the page stays with the game open");
    await OnUi(() => { foreach (var w in System.Windows.Application.Current.Windows.OfType<System.Windows.Window>().ToList()) w.Close(); });
    Expect(!Directory.EnumerateFiles(Paths.Logs).Any(f => { using var s = new StreamReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)); return s.ReadToEnd().Contains("SECRET"); }), "the link is in the log");
    Expect(await Accounts.RemoveAsync(a) && !Directory.Exists(Accounts.FolderOf(a)), "the sign-in stays after the account");
});
await Check("N2", "sem o WebView2 no PC: explica, fecha a janela e a conta fica; minimizada que enchia a tela volta cheia", async () =>
{
    Pc();
    L.Use(AppLanguage.English);
    var a = Accounts.Add("Ana", "", 0);
    Environment.SetEnvironmentVariable("WEBVIEW2_BROWSER_EXECUTABLE_FOLDER", Path.Combine(sandbox, "nothing-here"));
    try
    {
        await OnUi(() =>
        {
            var app = System.Windows.Application.Current;
            var main = new MainWindow("Accounts") { ShowActivated = false };
            main.Show();
            MessageDialog? question = null;
            System.Windows.WindowState? back = null;
            var clock = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            clock.Tick += (_, _) =>
            {
                if (app.Windows.OfType<MessageDialog>().FirstOrDefault() is not { } shown)
                    return;
                clock.Stop();
                question = shown;
                var page = app.Windows.OfType<BrowserWindow>().Single();
                page.WindowState = System.Windows.WindowState.Maximized;
                page.WindowState = System.Windows.WindowState.Minimized;
                BrowserWindow.Open(main, a);
                back = page.WindowState;
                shown.DialogResult = false;
            };
            clock.Start();
            BrowserWindow.Open(main, a);
            for (int i = 0; i < 100 && (question is null || app.Windows.OfType<BrowserWindow>().Any()); i++) Pump(100);
            clock.Stop();
            Same(((System.Windows.Controls.TextBlock?)question?.FindName("TitleText"))?.Text, "One piece of Windows is missing", "the question");
            Expect(!app.Windows.OfType<BrowserWindow>().Any() && Accounts.Find(a.Id) is not null, "after the answer");
            Same(back, System.Windows.WindowState.Maximized, "back from the taskbar");
            main.Close();
        });
    }
    finally { Environment.SetEnvironmentVariable("WEBVIEW2_BROWSER_EXECUTABLE_FOLDER", null); }
});

await Check("N3", "página da conta: o navegador cai e volta; a janela do Google fecha sozinha ou com a página; conta removida enquanto abre não deixa pasta", async () =>
{
    Pc();
    RobloxWindows.HasPlayer = () => true;
    L.Use(AppLanguage.English);
    using var site = new FakeRoblox { Answer = path => (200, null, $"<title>t</title><h1>{path}</h1>") };
    Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", site.Arguments);
    Account a = Accounts.Add("Ana", "", 0), b = Accounts.Add("Bia", "", 1);
    System.Windows.Window? main = null;
    BrowserWindow? window = null;
    Microsoft.Web.WebView2.Core.CoreWebView2 Web() => ((Microsoft.Web.WebView2.Wpf.WebView2)typeof(BrowserWindow).GetField("View", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!).CoreWebView2;
    string Said() => ((System.Windows.Controls.TextBlock)window!.FindName("MessageText")).Text;
    IEnumerable<T> Open<T>() => System.Windows.Application.Current.Windows.OfType<T>();
    async Task Until(string what, Func<bool> done)
    {
        bool yes = false;
        for (int i = 0; i < 150 && !yes; i++)
        {
            await OnUi(() => yes = done());
            if (!yes) await Task.Delay(200);
        }
        string now = "";
        if (!yes) await OnUi(() => now = Said());
        Expect(yes, $"never: {what}. It says: \"{now}\", asked {string.Join(' ', site.Asked)}");
    }
    await OnUi(() =>
    {
        main = new MainWindow("Accounts") { ShowActivated = false };
        main.Show();
        BrowserWindow.Open(main, a);
        window = Open<BrowserWindow>().Single();
    });
    await Until("the first page", () => Said().StartsWith("Choose a game"));
    await OnUi(() => { using var p = Process.GetProcessById((int)Web().BrowserProcessId); p.Kill(); });
    await Until("that it stopped", () => Said().StartsWith("The page stopped working"));
    await OnUi(() => typeof(BrowserWindow).GetMethod("OnReload", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(window, new object?[] { window, null }));
    await Until("the page again", () => Said().StartsWith("Choose a game") && Web() is not null);
    // Cancelled by the person: the page under it goes on.
    for (int round = 0; round < 2; round++)
    {
        await OnUi(() => _ = Web().ExecuteScriptAsync("window.entrada = window.open('https://accounts.google.com/', '_blank', 'width=500,height=600')"));
        await Until("Google's window", () => Open<SignInWindow>().Any(w => ((System.Windows.Controls.TextBlock)w.FindName("Address")).Text.StartsWith("accounts.google.com")));
        if (round == 0)
        {
            await OnUi(() => Open<SignInWindow>().Single().Close());
            string closed = "";
            for (int i = 0; i < 50 && closed != "true"; i++)
            {
                Task<string>? asking = null;
                await OnUi(() => asking = Web().ExecuteScriptAsync("window.entrada.closed"));
                closed = await asking!;
                await Task.Delay(100);
            }
            Same(closed, "true", "the page isn't told that it was cancelled");
            await OnUi(() => Expect(window!.IsVisible, "the page went away with it"));
        }
    }
    await OnUi(() => { BrowserWindow.CloseFor(a); Expect(!Open<SignInWindow>().Any(), "Google's window stays after the page"); });
    // Removed before its browser is ready.
    foreach (int wait in new[] { 0, 60, 250 })
    {
        var c = Accounts.Add("c" + wait, "", 2);
        Task<bool>? removing = null;
        await OnUi(() => BrowserWindow.Open(main!, c));
        await Task.Delay(wait);
        await OnUi(() => { BrowserWindow.CloseFor(c); removing = Accounts.RemoveAsync(c); });
        Expect(await removing!, $"held, removed after {wait} ms");
        await Task.Delay(2500);
        Expect(!Directory.Exists(Accounts.FolderOf(c)), $"its folder came back, removed after {wait} ms");
    }
    await OnUi(() => { foreach (var w in Open<System.Windows.Window>().ToList()) w.Close(); });
});
await Check("U2", "tudo o que o teclado alcança tem nome para o leitor de tela, nas páginas e nas janelas", async () =>
{
    var pc = Pc();
    L.Use(AppLanguage.Portuguese);
    var a = Accounts.Add("Ana", "nota", 0);
    pc.Start("RobloxPlayerBeta", now, window: true);
    RobloxWindows.Expect(a, now);
    pc.Start("RobloxPlayerBeta", now.AddSeconds(1), window: true);
    var unnamed = new List<string>();
    await OnUi(() =>
    {
        _ = Watch.LookAsync(); Pump(300);
        void Look(System.Windows.Window window, string where)
        {
            window.ShowActivated = false;
            window.Show(); Pump(200);
            void Each(System.Windows.DependencyObject at)
            {
                if (at is System.Windows.Controls.Primitives.ButtonBase or System.Windows.Controls.TextBox or System.Windows.Controls.ProgressBar && at is System.Windows.UIElement { IsVisible: true } piece
                    && System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(piece) is { } peer
                    && peer.GetName() is var name && (name.Length == 0 || name.Any(c => c >= '\uE000' && c <= '\uF8FF')) && piece is System.Windows.FrameworkElement { TemplatedParent: null } own)
                    unnamed.Add($"{where}: {own.GetType().Name} {own.Name}");
                for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(at); i++)
                    Each(System.Windows.Media.VisualTreeHelper.GetChild(at, i));
            }
            Each(window);
            window.Close();
        }
        foreach (var page in AppPages.All) Look(new MainWindow(page.Key), page.Key);
        var main = new MainWindow("Accounts") { ShowActivated = false };
        main.Show();
        Look(new AccountDialog(main, a), "AccountDialog");
        Look(new RiskWindow(main, "x", RiskWindow.Start), "RiskWindow");
        Look(Updating("http://127.0.0.1:1/"), "UpdateWindow");
        main.Close();
    });
    Same(string.Join(", ", unnamed), "", "without a name");
});
await Check("U3", "apelido repetido: avisa antes de salvar, sem impedir; na edição o cursor começa no fim", async () =>
{
    Pc();
    L.Use(AppLanguage.English);
    var a = Accounts.Add("Ana", "", 0);
    Accounts.Add("Bia", "", 1);
    await OnUi(() =>
    {
        var main = new MainWindow("Accounts") { ShowActivated = false };
        main.Show();
        string Told(AccountDialog dialog) => ((System.Windows.Controls.TextBlock)dialog.FindName("NicknameHelp")).Text;
        var dialog = new AccountDialog(main, null);
        var box = (System.Windows.Controls.TextBox)dialog.FindName("Nickname");
        string before = Told(dialog);
        box.Text = " ana ";
        Expect(Told(dialog) != before && ((System.Windows.Controls.Button)dialog.FindName("SaveButton")).IsEnabled, "not told: " + Told(dialog));
        box.Text = "Ana 2";
        Same(Told(dialog), before, "told for nothing");
        dialog.Close();
        dialog = new AccountDialog(main, a);
        Same(Told(dialog), before, "its own name");
        Same(((System.Windows.Controls.TextBox)dialog.FindName("Nickname")).CaretIndex, 3, "where the writing starts");
        dialog.Close();
        main.Close();
    });
});
await Check("K2", "pedir a atualização de novo enquanto ela baixa não baixa duas vezes; Esc desiste", async () =>
{
    Pc();
    var server = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);   // Takes the call and never answers.
    server.Start();
    string address = $"http://127.0.0.1:{((System.Net.IPEndPoint)server.LocalEndpoint).Port}/x";
    try
    {
        await OnUi(() =>
        {
            var main = new MainWindow("Settings") { ShowActivated = false };
            main.Show();
            var update = new UpdateInfo(new Version(9, 9, 9), "v9.9.9", address, 10, new string('a', 64));
            var first = UpdateWindow.RunAsync(main, update, Array.Empty<string>());
            var second = UpdateWindow.RunAsync(main, update, Array.Empty<string>());
            Pump(300);
            var open = System.Windows.Application.Current.Windows.OfType<UpdateWindow>().ToList();
            Same(open.Count, 1, "windows");
            Expect(second.IsCompleted && !second.Result && !first.IsCompleted, "the second goes on");
            System.Windows.Input.AccessKeyManager.ProcessKey(System.Windows.PresentationSource.FromVisual(open[0]), "\x1B", false);   // Esc
            for (int i = 0; i < 50 && !first.IsCompleted; i++) Pump(100);
            Expect(first.IsCompletedSuccessfully && !first.Result && !open[0].IsVisible, "Esc");
            main.Close();
        });
    }
    finally { server.Stop(); }
});

Console.WriteLine($"\n{ok} ok, {bugs} bugs");
try { Directory.Delete(sandbox, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
return bugs;

/// What needs the interface's thread: one for all of them, as there can only be one app.
async Task OnUi(Action body)
{
    if (screen is null)
    {
        var ready = new TaskCompletionSource<System.Windows.Threading.Dispatcher>();
        var thread = new Thread(() =>
        {
            typeof(System.Windows.Application).GetField("_resourceAssembly", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.SetValue(null, typeof(BloxCode.App).Assembly);
            var app = new QuietApp { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
            foreach (string look in new[] { "Manual.Light", "Styles", "Manual" })   // As App.xaml has them.
                app.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary { Source = new Uri($"/BloxContas;component/UI/Themes/{look}.xaml", UriKind.Relative) });
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
            ready.SetResult(System.Windows.Threading.Dispatcher.CurrentDispatcher);
            System.Windows.Threading.Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        screen = await ready.Task;
    }
    await screen.InvokeAsync(body).Task.WaitAsync(TimeSpan.FromSeconds(60));
}

void Pump(int milliseconds)
{
    var frame = new System.Windows.Threading.DispatcherFrame();
    var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
    timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
    timer.Start();
    System.Windows.Threading.Dispatcher.PushFrame(frame);
}

UpdateWindow Updating(string address) => (UpdateWindow)typeof(UpdateWindow).GetConstructors(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)[0].Invoke(new object[] { new UpdateInfo(new Version(9, 9, 9), "v9.9.9", address, 10, "") });

void Tag()
{
    var game = new System.Windows.Window { Left = 100, Top = 100, Width = 500, Height = 300, ShowActivated = false, Title = "teste da etiqueta" };
    game.Show();
    var handle = new System.Windows.Interop.WindowInteropHelper(game).Handle;
    var tag = new NameTag();
    void Placed(string when)
    {
        var inside = RobloxWindows.Inside(handle)!.Value;
        GetWindowRect(new System.Windows.Interop.WindowInteropHelper(tag).Handle, out var t);
        Expect(tag.IsVisible && Math.Abs((t.Left + t.Right) - (inside.Left + inside.Right)) <= 2 && t.Top == inside.Top + 6, $"{when}: visible {tag.IsVisible}, {t.Left},{t.Top}-{t.Right} in {inside}");
    }
    tag.Say(new Account { Id = "x", Nickname = "Conta de teste" }, handle, Environment.ProcessId);
    for (int i = 0; i < 3; i++) { tag.Follow(); Pump(100); }
    Placed("at first");
    int seen = 0;
    for (int i = 0; i < 24; i++)
    {
        game.Left += 9; game.Top += 3;
        Pump(30);
        if (i % 10 == 9) tag.Follow();   // The clock goes on meanwhile.
        if (tag.IsVisible) seen++;
    }
    Same(seen, 0, "seen while it moved");
    for (int i = 0; i < 3; i++) { tag.Follow(); Pump(100); }
    Placed("after moving");
    tag.Close(); game.Close();
}

void Live()
{
    var since = Stopwatch.StartNew();
    if (Process.GetProcessesByName("RobloxPlayerBeta").Length > 0)
        throw new Exception("a real Roblox is open: not touching anything");
    string shell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), fake = Path.Combine(sandbox, "RobloxPlayerBeta.exe"), asked = Path.Combine(sandbox, "asked.txt"), shots = Environment.GetEnvironmentVariable("CONTAS_SHOTS") ?? sandbox;
    File.Copy(shell, fake);
    Environment.SetEnvironmentVariable("BLOXCONTAS_LAUNCHER", Environment.ProcessPath);
    Environment.SetEnvironmentVariable("CONTAS_ASKED", asked);
    Environment.SetEnvironmentVariable("CONTAS_ROLE", "launcher");
    Environment.SetEnvironmentVariable("CONTAS_FAKE", fake);
    Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Path.Combine(sandbox, "todas-juntas"));   // The accounts must stay apart all the same.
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

    async Task Until(string what, Func<bool> done, int seconds = 60)   // With the PC busy, everything takes longer.
    {
        for (var clock = Stopwatch.StartNew(); !done(); await Task.Delay(200))
            if (clock.Elapsed.TotalSeconds > seconds)
                throw new Exception($"never: {what}, after {since.Elapsed.TotalSeconds:0} s (asked: {(File.Exists(asked) ? "yes" : "no")}, {Watch.Windows.Count} open, waiting for {RobloxWindows.Waiting?.Nickname ?? "nobody"}, the page says: {string.Join(" / ", app.Windows.OfType<BrowserWindow>().Select(b => ((System.Windows.Controls.TextBlock)b.FindName("MessageText")).Text))})");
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
            await Until("Roblox's page", () => view.IsVisible && view.CoreWebView2 is not null && RobloxSite.IsRoblox(view.CoreWebView2.Source), 90);
            // It is seen while it arrives; what this test does to it needs the whole of it.
            for (int i = 0; i < 150 && await view.CoreWebView2.ExecuteScriptAsync("document.readyState") != "\"complete\""; i++) await Task.Delay(200);
            await Task.Delay(3000);   // Its own scripts still make parts of the page again.
            if (count == 1)
            {
                Console.WriteLine("      página: " + view.CoreWebView2.Source);
                Shot("contas-login", new System.Windows.Interop.WindowInteropHelper(browser).Handle);
                // Somewhere else: nothing happens.
                await view.CoreWebView2.ExecuteScriptAsync("location.href='https://example.com/'");
                await Task.Delay(1200);
                Expect(RobloxSite.IsRoblox(view.CoreWebView2.Source) && !File.Exists(asked), "it left Roblox");
            }
            string link = $"location.href='roblox-player:1+launchmode:play+gameinfo:SECRET{count}+placelauncherurl:x'";
            if (count == 1)
            {
                // Without a click, the app asks before opening.
                await view.CoreWebView2.ExecuteScriptAsync($"setTimeout(() => {{ {link} }}, 6500)");   // The browser counts these scripts as a click, for five seconds.
                await Until("the question", () => app.Windows.OfType<MessageDialog>().Any() || File.Exists(asked), 40);
                await Task.Delay(500);
                Expect(!File.Exists(asked), "it opened without a click");
                // A second Play while the first is being decided opens nothing by itself.
                await (Task)typeof(BrowserWindow).GetMethod("PlayAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(browser, new object[] { "roblox-player:1+launchmode:play+gameinfo:SECRET0", true })!;
                var question = app.Windows.OfType<MessageDialog>().Single();
                Expect(!File.Exists(asked) && RobloxWindows.Waiting is null, "two at once");
                Shot("contas-pergunta", new System.Windows.Interop.WindowInteropHelper(question).Handle);
                ((System.Windows.Controls.Button)question.FindName("PrimaryButton")).RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            }
            else
            {
                // What the Play button does: a click, a moment for Roblox to answer, and the link.
                await view.CoreWebView2.ExecuteScriptAsync("document.body.insertAdjacentHTML('beforeend', '<button id=jogar style=\"position:fixed;left:0;top:0;width:200px;height:200px;z-index:2147483647\">Jogar</button>');"
                    + $"document.getElementById('jogar').onclick = () => setTimeout(() => {{ {link} }}, 1200)");
                foreach (string what in new[] { "mousePressed", "mouseReleased" })
                    await view.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", $"{{\"type\":\"{what}\",\"x\":60,\"y\":60,\"button\":\"left\",\"clickCount\":1}}");
                // Minimized at once, the page rests, but the game opens all the same.
                browser.WindowState = System.Windows.WindowState.Minimized;
                await Task.Delay(300);
                Expect(!view.IsVisible && view.CoreWebView2.MemoryUsageTargetLevel == Microsoft.Web.WebView2.Core.CoreWebView2MemoryUsageTargetLevel.Low, "it doesn't rest while minimized");
                await Task.Delay(1700);
                Expect(!app.Windows.OfType<MessageDialog>().Any(), "asked after a real click");
            }
            await Until($"window {count}", () => Watch.Windows.Count == count && Watch.Windows[^1].Account == account);
            await Until("the page to close", () => !app.Windows.OfType<BrowserWindow>().Any(), 15);
        }
        var lines = File.ReadAllLines(asked);
        Expect(lines.Length == 2 && !lines[0].Contains("-several") && lines[1].EndsWith(" -several"), string.Join(" | ", lines));
        Expect(!Directory.EnumerateFiles(Paths.Logs).Any(f => { using var s = new StreamReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)); return s.ReadToEnd().Contains("SECRET"); }), "the link is in the log");
        // One that was filling the screen when it was minimized comes back to its place too.
        ShowWindow(Watch.Windows[1].Handle, 3);
        await Task.Delay(300);
        ShowWindow(Watch.Windows[1].Handle, 6);
        await Task.Delay(300);
        await Task.Run(() => RobloxWindows.Arrange(Watch.Windows));
        await Task.Delay(1500);
        var tags = app.Windows.OfType<NameTag>().ToList();
        Same(tags.Count, 2, "names");
        Same(FindWindow(null, AppInfo.Name), new System.Windows.Interop.WindowInteropHelper(main).Handle, "what a second copy brings forward");
        var places = Watch.Windows.Select(w => RobloxWindows.Inside(w.Handle)!.Value).ToList();
        Expect(Math.Abs(places[0].Right - places[1].Left) < 30 && places[0].Top == places[1].Top, $"not side by side: {places[0]} {places[1]}");
        foreach (var place in places)
        {
            var top = GetAncestor(WindowFromPoint(((long)(place.Top + 120) << 32) | (uint)((place.Left + place.Right) / 2)), 2);
            _ = GetWindowThreadProcessId(top, out int owner);
            using var process = Process.GetProcessById(owner);
            // Something else on this PC may have come up just now: only this app's own windows would be a mistake.
            if (Watch.Windows.All(w => w.Handle != top)) Console.WriteLine("      na frente do jogo: " + process.ProcessName);
            Expect(owner != Environment.ProcessId, "this app is over the games");
        }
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
        await Until("everything closed", () => Watch.Windows.Count == 0 && !app.Windows.OfType<NameTag>().Any(), 20);
        // Another program, in a page of its own: the browser takes only one of these until somebody clicks.
        BrowserWindow.Open(main, Accounts.All[0]);
        var last = app.Windows.OfType<BrowserWindow>().Single();
        var page2 = (Microsoft.Web.WebView2.Wpf.WebView2)last.FindName("View");
        await Until("the page again", () => page2.IsVisible && page2.CoreWebView2 is not null, 90);
        await page2.CoreWebView2.ExecuteScriptAsync("location.href='roblox-studio:1+x'");
        await Task.Delay(1500);
        Same(File.ReadAllLines(asked).Length, 2, "asked for Studio");
        // The browser behind the page ends by itself: the app says so, and Reload brings the page back.
        Process.GetProcessById((int)page2.CoreWebView2.BrowserProcessId).Kill();
        var message = (System.Windows.Controls.TextBlock)last.FindName("MessageText");
        await Until("the message about the page", () => message.IsVisible && message.Text == L.T("The page stopped working. Click Reload to open it again."), 40);
        Shot("contas-parou", new System.Windows.Interop.WindowInteropHelper(last).Handle);
        typeof(BrowserWindow).GetMethod("OnReload", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(last, new object?[] { last, null });
        Microsoft.Web.WebView2.Wpf.WebView2 Now() => (Microsoft.Web.WebView2.Wpf.WebView2)typeof(BrowserWindow).GetField("View", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(last)!;
        await Until("the page after the crash", () => Now() != page2 && Now().IsVisible && RobloxSite.IsRoblox(Now().CoreWebView2?.Source), 90);
        Expect(!message.IsVisible, "still says it stopped");
        last.WindowState = System.Windows.WindowState.Maximized;
        await Task.Delay(1500);
        Shot("contas-cheia", new System.Windows.Interop.WindowInteropHelper(last).Handle);
        last.WindowState = System.Windows.WindowState.Minimized;
        await Task.Delay(500);
        last.WindowState = System.Windows.WindowState.Normal;
        await Until("the page back from the taskbar", () => Now().IsVisible && Now().CoreWebView2.MemoryUsageTargetLevel == Microsoft.Web.WebView2.Core.CoreWebView2MemoryUsageTargetLevel.Normal, 10);
        // Google's sign-in: a window of the app's, known to the page, that goes away with it.
        await Now().CoreWebView2.ExecuteScriptAsync("window.entrada = window.open('https://accounts.google.com/', '_blank', 'width=500,height=600')");
        await Until("Google's page", () => app.Windows.OfType<SignInWindow>().SingleOrDefault()?.Title == Accounts.All[0].Nickname
            && ((System.Windows.Controls.TextBlock)app.Windows.OfType<SignInWindow>().Single().FindName("Address")).Text.StartsWith("accounts.google.com/"), 60);
        await Task.Delay(2500);
        var google = app.Windows.OfType<SignInWindow>().Single();
        Shot("contas-google", new System.Windows.Interop.WindowInteropHelper(google).Handle);
        Same(await Now().CoreWebView2.ExecuteScriptAsync("window.entrada !== null && !window.entrada.closed"), "true", "the page lost the window it opened");
        BrowserWindow.CloseFor(Accounts.All[0]);
        Expect(!app.Windows.OfType<SignInWindow>().Any(), "Google's page stays after the account's");
        Expect(await Accounts.RemoveAsync(Accounts.All[0]), "the browser still holds the folder");
        Expect(!Directory.Exists(Path.Combine(sandbox, "todas-juntas")), "the accounts were put together");
    }
}

[System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool PrintWindow(IntPtr window, IntPtr dc, uint how);
[System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern IntPtr FindWindow(string? kind, string title);
[System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr WindowFromPoint(long point);
[System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, uint which);
[System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window, out int pid);
[System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int how);
[System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Edges edges);
struct Edges { public int Left, Top, Right, Bottom; }

/// <summary>The look of the app without its start: WPF opens the whole app by itself once messages are pumped, and its first question waits for a click.</summary>
sealed class QuietApp : BloxCode.App
{
    protected override void OnStartup(System.Windows.StartupEventArgs e) { }
}
