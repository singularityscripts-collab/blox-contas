using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BloxCode.Core;

/// <summary>A Roblox window that is open; <paramref name="Account"/> is null when this app didn't open it.</summary>
public sealed record RobloxWindow(ProcessEntry Process, IntPtr Handle, Account? Account);

public enum LaunchResult { Started, NeedsBloxCode, Failed }

/// <summary>
/// Which Roblox window is which account. The app hands Roblox's own link to the player and takes the next window that appears
/// as that account's: it asks Roblox nothing and reads nothing from it.
/// </summary>
public static class RobloxWindows
{
    public const string Player = "RobloxPlayerBeta";
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(6);   // Roblox may have to update first.

    public static IOptimizerSystem Pc { get; set; } = new WindowsOptimizerSystem();
    /// <summary>The window of a process, asked of Windows; the tests answer themselves.</summary>
    public static Func<int, IntPtr> HandleOf { get; set; } = MainWindowOf;

    /// <summary>The account whose window hasn't appeared yet.</summary>
    public static Account? Waiting { get; private set; }
    private static HashSet<(int, DateTime?)> _before = new();
    private static DateTime _until;

    private static List<ProcessEntry> Open()
    {
        // Without a window it is the one Roblox leaves by the clock.
        var owners = Pc.WindowOwners();
        return Pc.Processes(Player).Where(p => owners?.Contains(p.Pid) != false).ToList();
    }

    private static bool Same(KnownWindow window, ProcessEntry process) => window.Pid == process.Pid && process.StartedAt is { } at && Math.Abs((at - window.StartedAt).TotalSeconds) < 1;

    /// <summary>What is open now, in the order it was opened. Gives the window that was being waited for to its account.</summary>
    public static List<RobloxWindow> Look(DateTime now)
    {
        var open = Open().OrderBy(p => p.StartedAt).ToList();
        var known = Accounts.Data.Windows;
        int gone = known.RemoveAll(w => !open.Any(p => Same(w, p)));
        if (Waiting is { } account)
        {
            if (open.FirstOrDefault(p => p.StartedAt is not null && !_before.Contains((p.Pid, p.StartedAt)) && !known.Any(w => Same(w, p))) is { } mine)
            {
                known.Add(new KnownWindow(mine.Pid, mine.StartedAt!.Value, account.Id));
                gone++;
                Waiting = null;
            }
            else if (now > _until)
                Waiting = null;
        }
        if (gone > 0)
            Accounts.Save();
        return open.Select(p => new RobloxWindow(p, HandleOf(p.Pid), Accounts.Find(known.FirstOrDefault(w => Same(w, p))?.Account))).ToList();
    }

    public static void Expect(Account account, DateTime now)
    {
        _before = Open().Select(p => (p.Pid, p.StartedAt)).ToHashSet();
        (Waiting, _until) = (account, now + Patience);
        account.LastOpened = DateTime.Now;
        Accounts.Save();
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

    /// <summary>1.18 is the first that takes "-several" (1.17.9 is its test copy); an older one would open the game over the one that is open.</summary>
    public static bool Understands(string? version) => Version.TryParse(version, out var v) && v >= new Version(1, 17, 9);

    /// <summary>Opens Roblox with the link its page gave. Several at once is something Blox Code knows how to do.</summary>
    public static LaunchResult Launch(string link, bool several)
    {
        if (!RobloxSite.IsPlayLink(link))
            return LaunchResult.Failed;
        try
        {
            ProcessStartInfo start;
            if (several || Paths.IsXdg)
            {
                if (BloxCode is not { } program)
                    return LaunchResult.NeedsBloxCode;
                start = new ProcessStartInfo(program) { UseShellExecute = false };
                start.ArgumentList.Add(link);
                if (several)
                    start.ArgumentList.Add("-several");
            }
            else
                start = new ProcessStartInfo(link) { UseShellExecute = true };   // Whatever opens Roblox on this PC.
            Process.Start(start)?.Dispose();
            Logger.Info("RobloxWindows::Launch", several ? "Asked Blox Code for one more window" : "Handed the link over");
            return LaunchResult.Started;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            Logger.Warn("RobloxWindows::Launch", ex.Message);   // The link itself, which signs in, is never in the message.
            return LaunchResult.Failed;
        }
    }

    // ---- The windows -----------------------------------------------------------------------------

    /// <summary>Like their X; what is still there after some seconds, without a window, is ended so its memory is free.</summary>
    public static async Task CloseAsync(IReadOnlyList<RobloxWindow> windows, TimeSpan patience)
    {
        foreach (var window in windows)
            Pc.AskToClose(window.Process, hidden: false);
        bool Left(RobloxWindow w) => Pc.Processes(Player).Any(p => p.Pid == w.Process.Pid && p.StartedAt == w.Process.StartedAt);
        for (var clock = Stopwatch.StartNew(); clock.Elapsed < patience && windows.Any(Left); )
            await Task.Delay(200);
        foreach (var window in windows.Where(Left))
            if (!Pc.End(window.Process, out string? problem) && problem is not null)
                Logger.Info("RobloxWindows::Close", problem);
    }

    public static void Show(RobloxWindow window)
    {
        if (window.Handle == IntPtr.Zero)
            return;
        if (IsIconic(window.Handle))
            ShowWindow(window.Handle, Restore);
        SetForegroundWindow(window.Handle);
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

    /// <summary>Side by side, on the main screen.</summary>
    public static void Arrange(IReadOnlyList<RobloxWindow> windows)
    {
        var shown = windows.Where(w => w.Handle != IntPtr.Zero).ToList();
        var area = new Rect();
        if (shown.Count == 0 || !SystemParametersInfo(0x30, 0, ref area, 0))   // SPI_GETWORKAREA
            return;
        foreach (var (window, place) in shown.Zip(Tiles(shown.Count, area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top)))
        {
            ShowWindow(window.Handle, Restore);   // Neither minimized nor maximized.
            // Windows draws a border nobody sees around each window: without this there are gaps.
            int l = 0, t = 0, r = 0, b = 0;
            if (GetWindowRect(window.Handle, out var whole) && DwmGetWindowAttribute(window.Handle, 9, out var seen, Marshal.SizeOf<Rect>()) == 0)
                (l, t, r, b) = (seen.Left - whole.Left, seen.Top - whole.Top, whole.Right - seen.Right, whole.Bottom - seen.Bottom);
            SetWindowPos(window.Handle, IntPtr.Zero, place.X - l, place.Y - t, place.Width + l + r, place.Height + t + b, 0x4 | 0x10);   // NOZORDER | NOACTIVATE
        }
    }

    /// <summary>The inside of a window in screen pixels; null when it is minimized or gone.</summary>
    public static (int Left, int Top, int Right, int Bottom)? Inside(IntPtr window)
    {
        var corner = new Point();
        return window != IntPtr.Zero && !IsIconic(window) && GetClientRect(window, out var rect) && ClientToScreen(window, ref corner) && rect.Right > 0
            ? (corner.X, corner.Y, corner.X + rect.Right, corner.Y + rect.Bottom) : null;
    }

    private static IntPtr MainWindowOf(int pid)
    {
        IntPtr best = IntPtr.Zero;
        long size = -1;
        EnumWindows((window, _) =>
        {
            _ = GetWindowThreadProcessId(window, out int owner);
            if (owner == pid && IsWindowVisible(window) && GetWindow(window, 4) == IntPtr.Zero && GetWindowRect(window, out var r)
                && (long)(r.Right - r.Left) * (r.Bottom - r.Top) is var area && area > size)
                (best, size) = (window, area);
            return true;
        }, IntPtr.Zero);
        return best;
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
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint which);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int how);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] private static extern bool SystemParametersInfo(int what, int size, ref Rect value, int how);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Rect value, int size);
}
