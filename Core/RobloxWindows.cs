using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace BloxCode.Core;

/// <summary>A Roblox window that is open; <paramref name="Account"/> is null when this app didn't open it.</summary>
/// <param name="Notice">What Roblox says in a box of its own, with no game behind it: it gave an error, and nobody is playing.</param>
public sealed record RobloxWindow(ProcessEntry Process, IntPtr Handle, Account? Account, string? Notice = null);

public enum LaunchResult { Started, NeedsBloxCode, Failed }

/// <summary>
/// Which Roblox window is which account. The app hands Roblox's own link to the player and takes the next window that appears
/// as that account's: it asks Roblox nothing and reads nothing from it.
/// </summary>
public static class RobloxWindows
{
    public const string Player = "RobloxPlayerBeta";
    /// <summary>What Roblox runs to update itself; it starts the player again when it is done.</summary>
    private static readonly string[] Updaters = { "RobloxPlayerInstaller", "RobloxPlayerLauncher" };
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(6);   // Roblox may have to update first.
    private static readonly TimeSpan Starting = TimeSpan.FromMinutes(1);   // From the end of an update to the game's window.
    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(45);   // For Blox Code to download Roblox; its window may be left open for other reasons.
    private static readonly TimeSpan Blink = TimeSpan.FromSeconds(10);     // One window closes before the next one opens.
    private static readonly TimeSpan JustOpened = TimeSpan.FromSeconds(90);

    public static IOptimizerSystem Pc { get; set; } = new WindowsOptimizerSystem();
    /// <summary>The window of a process, asked of Windows; the tests answer themselves.</summary>
    public static Func<int, IntPtr> HandleOf { get; set; } = MainWindowOf;
    /// <summary>The words of the box a process shows instead of a game; null when there is none.</summary>
    public static Func<int, string?> NoticeOf { get; set; } = BoxOf;

    /// <summary>The account whose window hasn't appeared yet.</summary>
    public static Account? Waiting { get; private set; }
    public static DateTime WaitingSince { get; private set; }
    private static HashSet<(int, DateTime?)> _before = new();
    private static DateTime _until;
    private static volatile int _wait;   // Counts the waits, to tell a look from before one.
    private static readonly Dictionary<KnownWindow, DateTime> Windowless = new();

    /// <summary>What Windows said at one moment. Asking takes a while, so it is done away from the interface, and touches nothing.</summary>
    /// <param name="Sure">Windows told which processes have a window. One without is the one Roblox leaves by the clock.</param>
    public sealed record Sight(int Wait, bool Sure, List<(ProcessEntry Process, bool HasWindow, IntPtr Handle, string? Notice)> Players);

    public static Sight See()
    {
        int wait = _wait;
        var owners = Pc.WindowOwners();
        var players = Pc.Processes(Player).OrderBy(p => p.StartedAt).Select(p => (p, HasWindow: owners?.Contains(p.Pid) != false)).ToList();
        return new Sight(wait, owners is not null, players.Select(p => (p.p, p.HasWindow, p.HasWindow ? HandleOf(p.p.Pid) : IntPtr.Zero, p.HasWindow ? NoticeOf(p.p.Pid) : null)).ToList());
    }

    private static bool Same(KnownWindow window, ProcessEntry process) => window.Pid == process.Pid && process.StartedAt is { } at && Math.Abs((at - window.StartedAt).TotalSeconds) < 1;

    public static List<RobloxWindow> Look(DateTime now) => Settle(See(), now);

    /// <summary>
    /// What is open now, in the order it was opened. Gives the window that was being waited for to its account.
    /// It changes the list of accounts, so only the interface's thread calls it.
    /// </summary>
    public static List<RobloxWindow> Settle(Sight sight, DateTime now)
    {
        var open = sight.Players.Where(p => p.HasWindow).ToList();
        var known = Accounts.Data.Windows;
        Account? updating = null;
        int changes = known.RemoveAll(w =>
        {
            var process = sight.Players.FirstOrDefault(p => Same(w, p.Process));
            if (process.Process is null)
            {
                Windowless.Remove(w);
                // It closed just after opening because it has to update: the same launch goes on when the installer is done.
                if (now - w.StartedAt < JustOpened && IsUpdating())
                    updating = Accounts.Find(w.Account);
                return true;
            }
            if (process.HasWindow)
            {
                Windowless.Remove(w);
                return false;
            }
            Windowless.TryAdd(w, now);
            return now - Windowless[w] > Blink && Windowless.Remove(w);
        });
        if (updating is not null && Waiting is null)
            Wait(updating, now, open.Select(p => p.Process));
        else if (Waiting is { } account && sight.Wait == _wait)
        {
            if (sight.Sure && open.Select(p => p.Process).FirstOrDefault(p => p.StartedAt is not null && !_before.Contains((p.Pid, p.StartedAt)) && !known.Any(w => Same(w, p))) is { } mine)
            {
                known.Add(new KnownWindow(mine.Pid, mine.StartedAt!.Value, account.Id));
                if (open.First(p => p.Process == mine).Notice is null)
                    account.LastOpened = DateTime.Now;
                changes++;
                Waiting = null;
            }
            else if (now > _until - Starting)   // Only near the end: asking Windows about other programs takes a moment.
            {
                if (IsUpdating() || IsOpenerBusy(now))
                    _until = now + Starting;
                else if (now > _until)
                    Waiting = null;
            }
        }
        if (changes > 0)
            Accounts.Save();
        return open.Select(p => new RobloxWindow(p.Process, p.Handle, Accounts.Find(known.FirstOrDefault(w => Same(w, p.Process))?.Account), p.Notice)).ToList();
    }

    private static bool IsUpdating() => Updaters.Any(name => Pc.Processes(name).Count > 0);

    /// <summary>The Blox Code that was asked for this game is still at it: it downloads Roblox itself when there is a new version.</summary>
    private static bool IsOpenerBusy(DateTime now) => now - WaitingSince < Longest && Pc.Processes("BloxCode").Any(p => p.StartedAt >= WaitingSince);

    /// <summary>The next window that appears is this account's.</summary>
    public static void Expect(Account account, DateTime now)
    {
        var sight = See();
        // One that stayed by the clock after its window closed may be the very one that opens the next game.
        Accounts.Data.Windows.RemoveAll(w => sight.Players.Any(p => !p.HasWindow && Same(w, p.Process)));
        Wait(account, now, sight.Players.Where(p => p.HasWindow).Select(p => p.Process));
    }

    private static void Wait(Account account, DateTime now, IEnumerable<ProcessEntry> open)
    {
        _before = open.Select(p => (p.Pid, p.StartedAt)).ToHashSet();
        (Waiting, WaitingSince, _until) = (account, now, now + Patience);
        _wait++;
    }

    public static void StopWaiting() => Waiting = null;

    /// <summary>
    /// How many at once this PC can take. Roblox uses from 1.5 to 2 GB in each window, and Windows needs its own.
    /// </summary>
    public static int Limit(long memory) => (int)Math.Clamp((memory / 1073741824.0 - 3.5) / 1.8, 1, 8);

    public static (long Total, long Free) Memory()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref status) ? ((long)status.TotalPhys, (long)status.AvailPhys) : (8L << 30, 4L << 30);
    }

    // ---- Opening ---------------------------------------------------------------------------------

    /// <summary>The Blox Code on this PC. In a test folder nothing opens, unless the test says what to open instead.</summary>
    public static string? BloxCode =>
        Paths.IsXdg ? Environment.GetEnvironmentVariable("BLOXCONTAS_LAUNCHER") is { Length: > 0 } fake ? fake : null
        : Path.Combine(Paths.LocalAppData, "BloxCode", "BloxCode.exe") is var installed && File.Exists(installed) && Understands(FileVersionInfo.GetVersionInfo(installed).FileVersion) ? installed : null;

    /// <summary>Nothing here opens a game: no Blox Code, and no program for the links of Roblox's Play button.</summary>
    public static bool IsMissing => BloxCode is null && !HasPlayer();

    /// <summary>Whether Windows has a program for those links; the tests answer themselves.</summary>
    public static Func<bool> HasPlayer { get; set; } = () => HasPlayerIn(Registry.ClassesRoot, Registry.CurrentUser);

    /// <summary>In doubt it is there: Windows then says what it has to say when the game opens.</summary>
    public static bool HasPlayerIn(RegistryKey classes, RegistryKey user)
    {
        try
        {
            // Chosen by the person in Windows' settings, which may be an app without a file to look for.
            using var choice = user.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\roblox-player\UserChoice");
            if (choice?.GetValue("ProgId") is string { Length: > 0 } chosen && chosen != "roblox-player")
                return true;
            // Roblox uninstalled by deleting its folder leaves this behind, pointing to nothing.
            using var command = classes.OpenSubKey(@"roblox-player\shell\open\command");
            if (command?.GetValue("") is not string { Length: > 0 } line)
                return false;
            line = Environment.ExpandEnvironmentVariables(line.Trim());
            string file = line.StartsWith('"') ? line[1..].Split('"')[0]
                : line.IndexOf(".exe", StringComparison.OrdinalIgnoreCase) is > 0 and var end ? line[..(end + 4)] : line;
            return !Path.IsPathFullyQualified(file) || File.Exists(file);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Logger.Warn("RobloxWindows::HasPlayer", ex.Message);
            return true;
        }
    }

    /// <summary>1.18 is the first that takes "-several" (1.17.9 is its test copy); an older one would open the game over the one that is open.</summary>
    public static bool Understands(string? version) => Version.TryParse(version, out var v) && v >= new Version(1, 17, 9);

    /// <summary>
    /// Opens Roblox with the link its page gave, by Blox Code when it is here: what Windows has for those links may be
    /// a copy of Roblox that another program left behind. Several at once is something only Blox Code knows how to do.
    /// </summary>
    public static LaunchResult Launch(string link, bool several)
    {
        if (!RobloxSite.IsPlayLink(link))
            return LaunchResult.Failed;
        try
        {
            ProcessStartInfo start;
            var program = BloxCode;
            if (program is null && (several || Paths.IsXdg))
                return LaunchResult.NeedsBloxCode;
            if (program is not null)
            {
                start = new ProcessStartInfo(program) { UseShellExecute = false };
                start.ArgumentList.Add(link);
                if (several)
                    start.ArgumentList.Add("-several");
            }
            else
                start = new ProcessStartInfo(link) { UseShellExecute = true };   // Whatever opens Roblox on this PC.
            Process.Start(start)?.Dispose();
            Logger.Info("RobloxWindows::Launch", several ? "Asked Blox Code for one more window" : program is not null ? "Asked Blox Code" : "Handed the link to Windows");
            return LaunchResult.Started;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            // Only its number: the message repeats what was to be opened, and that link signs in.
            Logger.Warn("RobloxWindows::Launch", $"{ex.GetType().Name} {(ex as System.ComponentModel.Win32Exception)?.NativeErrorCode ?? ex.HResult}");
            return LaunchResult.Failed;
        }
    }

    // ---- The windows -----------------------------------------------------------------------------

    /// <summary>
    /// Like their X; what is still there after some seconds, by the clock or not answering, is ended so its memory is free.
    /// False when one of them wouldn't go.
    /// </summary>
    public static Task<bool> CloseAsync(IReadOnlyList<RobloxWindow> windows, TimeSpan patience) => Task.Run(async () =>
    {
        foreach (var window in windows)
            Pc.AskToClose(window.Process, hidden: false);
        List<RobloxWindow> Left()
        {
            var open = Pc.Processes(Player);
            return windows.Where(w => open.Any(p => p.Pid == w.Process.Pid && p.StartedAt == w.Process.StartedAt)).ToList();
        }
        for (var clock = Stopwatch.StartNew(); clock.Elapsed < patience && Left().Count > 0; )
            await Task.Delay(200);
        foreach (var window in Left())
            if (!Pc.End(window.Process, out string? problem) && problem is not null)
                Logger.Info("RobloxWindows::Close", problem);
        for (int i = 0; i < 10 && Left().Count > 0; i++)
            await Task.Delay(100);   // Ending takes a moment.
        return Left().Count == 0;
    });

    public static void Show(RobloxWindow window)
    {
        // Asked again: Roblox closes its first window and opens another while it starts.
        var handle = HandleOf(window.Process.Pid);
        if (handle == IntPtr.Zero)
            return;
        if (IsIconic(handle))
            ShowWindowAsync(handle, Restore);   // Without waiting for a game that isn't answering.
        SetForegroundWindow(handle);
    }

    /// <summary>The place of each of <paramref name="count"/> windows: columns first, the last row stretched to fill.</summary>
    public static List<(int X, int Y, int Width, int Height)> Tiles(int count, int left, int top, int width, int height)
    {
        var places = new List<(int, int, int, int)>();
        if (count <= 0)
            return places;
        int columns = (int)Math.Ceiling(Math.Sqrt(count)), rows = (int)Math.Ceiling(count / (double)columns);
        for (int i = 0; i < count; i++)
        {
            int row = i / columns, inRow = row == rows - 1 ? count - columns * (rows - 1) : columns, column = i % columns;
            int x = width * column / inRow, y = height * row / rows;
            places.Add((left + x, top + y, width * (column + 1) / inRow - x, height * (row + 1) / rows - y));
        }
        return places;
    }

    /// <summary>The games side by side, on the main screen; not the boxes with an error, which would be stretched. Each window answers for itself, which may take a while: not for the interface's thread.</summary>
    public static void Arrange(IReadOnlyList<RobloxWindow> windows)
    {
        // One that isn't answering would hold the others up.
        var shown = windows.Where(w => w.Notice is null).Select(w => HandleOf(w.Process.Pid)).Where(h => h != IntPtr.Zero && !IsHungAppWindow(h)).ToList();
        var area = new Rect();
        if (shown.Count == 0 || !SystemParametersInfo(0x30, 0, ref area, 0))   // SPI_GETWORKAREA
            return;
        foreach (var (window, place) in shown.Zip(Tiles(shown.Count, area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top)))
        {
            ShowWindow(window, Restore);
            if (IsZoomed(window))
                ShowWindow(window, Restore);   // Minimized while it filled the screen: the first one only brought it back.
            // In front of everything and right back among the others: what was over them, this app included, would hide them.
            foreach (int over in new[] { -1, -2 })
                SetWindowPos(window, over, 0, 0, 0, 0, 0x1 | 0x2 | 0x10);   // NOSIZE | NOMOVE | NOACTIVATE
            // Twice: coming from a screen with another scale, Windows resizes it on the way.
            for (int i = 0; i < 2; i++)
            {
                // Windows draws a border nobody sees around each window: without this there are gaps.
                int l = 0, t = 0, r = 0, b = 0;
                if (GetWindowRect(window, out var whole) && DwmGetWindowAttribute(window, 9, out Rect seen, Marshal.SizeOf<Rect>()) == 0)
                    (l, t, r, b) = (seen.Left - whole.Left, seen.Top - whole.Top, whole.Right - seen.Right, whole.Bottom - seen.Bottom);
                SetWindowPos(window, IntPtr.Zero, place.X - l, place.Y - t, place.Width + l + r, place.Height + t + b, 0x4 | 0x10);   // NOZORDER | NOACTIVATE
            }
        }
    }

    /// <summary>The inside of a window in screen pixels; null when it is minimized, on another of Windows' desktops or gone.</summary>
    public static (int Left, int Top, int Right, int Bottom)? Inside(IntPtr window)
    {
        var corner = new Point();
        return window != IntPtr.Zero && !IsIconic(window) && !IsAway(window) && GetClientRect(window, out var rect) && ClientToScreen(window, ref corner) && rect.Right > 0
            ? (corner.X, corner.Y, corner.X + rect.Right, corner.Y + rect.Bottom) : null;
    }

    /// <summary>Open but not drawn, as on another virtual desktop.</summary>
    private static bool IsAway(IntPtr window) => DwmGetWindowAttribute(window, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    private static IntPtr MainWindowOf(int pid)
    {
        IntPtr best = IntPtr.Zero;
        long size = long.MinValue;
        EnumWindows((window, _) =>
        {
            _ = GetWindowThreadProcessId(window, out int owner);
            if (owner == pid && IsWindowVisible(window) && GetWindow(window, 4) == IntPtr.Zero && GetWindowRect(window, out var r)
                && (long)(r.Right - r.Left) * (r.Bottom - r.Top) - (IsBox(window) ? 1L << 40 : 0) is var area && area > size)
                (best, size) = (window, area);
            return true;
        }, IntPtr.Zero);
        return best;
    }

    /// <summary>One of Windows' message boxes.</summary>
    private static bool IsBox(IntPtr window) => ClassOf(window) == "#32770";

    private static string? BoxOf(int pid)
    {
        IntPtr box = IntPtr.Zero;
        bool game = false;
        EnumWindows((window, _) =>
        {
            _ = GetWindowThreadProcessId(window, out int owner);
            if (owner != pid || !IsWindowVisible(window) || !GetWindowRect(window, out var r) || r.Right <= r.Left || r.Bottom <= r.Top)
                return true;
            if (IsBox(window))
                box = window;
            else
                game = true;
            return true;
        }, IntPtr.Zero);
        if (game || box == IntPtr.Zero)
            return null;
        var words = new List<string>();
        bool button = false;
        EnumChildWindows(box, (child, _) =>
        {
            string kind = ClassOf(child);
            button |= kind == "Button" && IsWindowVisible(child);
            if (kind == "Static" && IsWindowVisible(child) && WordsOf(child) is { Length: > 0 } text)
                words.Add(text);
            return true;
        }, IntPtr.Zero);
        // Without a button nobody has to answer it: something of Roblox's that shows while it opens.
        return button ? string.Join(" ", words.Prepend(WordsOf(box)).SelectMany(w => w.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))) : null;
    }

    private static string ClassOf(IntPtr window)
    {
        var name = new StringBuilder(64);
        _ = GetClassName(window, name, name.Capacity);
        return name.ToString();
    }

    /// <summary>Asked of the window itself, but never waiting for one that isn't answering.</summary>
    private static string WordsOf(IntPtr window)
    {
        var text = new StringBuilder(500);
        return SendMessageTimeout(window, 0xD, text.Capacity, text, 0x2, 300, out _) == IntPtr.Zero ? "" : text.ToString().Trim();   // WM_GETTEXT, ABORTIFHUNG
    }

    private const int Restore = 9;
    private struct Point { public int X, Y; }
    private struct Rect { public int Left, Top, Right, Bottom; }
    private delegate bool Each(IntPtr window, IntPtr data);
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Each each, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr window, Each each, IntPtr data);
    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int size);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr size, StringBuilder text, uint how, uint milliseconds, out IntPtr result);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint which);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int how);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr window, int how);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] private static extern bool SystemParametersInfo(int what, int size, ref Rect value, int how);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Rect value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
}
