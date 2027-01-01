using System.Windows;
using System.Windows.Threading;
using BloxCode.Core;

namespace BloxCode.UI;

/// <summary>Looks at which Roblox windows are open, whatever page is showing, and keeps the names over them.</summary>
public static class Watch
{
    private static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private static readonly DispatcherTimer Tags = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private static readonly Dictionary<int, NameTag> Shown = new();
    private static string _last = "";
    private static Task? _looking;

    public static List<RobloxWindow> Windows { get; private set; } = new();
    /// <summary>Those with a game, and not just a box with an error.</summary>
    public static IEnumerable<RobloxWindow> Games => Windows.Where(w => w.Notice is null);
    public static event Action? Changed;
    /// <summary>The window that was being waited for is here.</summary>
    public static event Action<Account>? Arrived;
    /// <summary>Instead of the game came a box with an error.</summary>
    public static event Action<Account, string>? Refused;

    static Watch()
    {
        Timer.Tick += (_, _) =>
        {
            if (_looking is not { IsCompleted: false })
                _ = LookAsync();
        };
        Tags.Tick += (_, _) => PlaceTags();
    }

    public static void Start()
    {
        Timer.Start();
        _ = LookAsync();
        // The names are windows too: left open, they would keep the app alive.
        Application.Current.Exit += (_, _) => { Timer.Stop(); Tags.Stop(); };
    }

    /// <summary>When it ends, <see cref="Windows"/> is no older than the call.</summary>
    public static async Task LookAsync()
    {
        if (_looking is { IsCompleted: false } before)
            await before;   // It may have asked Windows before what the caller just did.
        if (_looking is not { IsCompleted: false })
            _looking = LookOnceAsync();
        await _looking;
    }

    private static async Task LookOnceAsync()
    {
        try
        {
            var waiting = RobloxWindows.Waiting;
            var sight = await Task.Run(RobloxWindows.See);
            Windows = RobloxWindows.Settle(sight, DateTime.UtcNow);
            if (waiting is not null && RobloxWindows.Waiting is null && Windows.LastOrDefault(w => w.Account == waiting) is { } mine)
            {
                if (mine.Notice is { } notice)
                {
                    Logger.Warn("Watch", "Roblox said: " + notice);
                    Refused?.Invoke(waiting, notice);
                }
                else
                    Arrived?.Invoke(waiting);
            }
            string now = $"{RobloxWindows.Waiting?.Id}/{string.Join(',', Windows.Select(w => $"{w.Process.Pid}:{w.Account?.Id}:{w.Account?.Nickname}:{w.Account?.Colour}:{w.Notice}"))}";
            if (now != _last)
            {
                _last = now;
                Changed?.Invoke();
            }
            RefreshTags();
        }
        catch (Exception ex) { Logger.Error("Watch", ex); }
    }

    /// <summary>One name for each game we know, made and taken away as they come and go. A single one needs no telling apart.</summary>
    public static void RefreshTags()
    {
        var games = Games.ToList();
        var wanted = Accounts.Data.NameTags && games.Count > 1 ? games.Where(w => w.Account is not null && w.Handle != IntPtr.Zero).ToDictionary(w => w.Process.Pid) : new();
        foreach (var (pid, tag) in Shown.Where(s => !wanted.ContainsKey(s.Key)).ToList())
        {
            tag.Close();
            Shown.Remove(pid);
        }
        foreach (var (pid, window) in wanted)
        {
            if (!Shown.TryGetValue(pid, out var tag))
                Shown[pid] = tag = new NameTag();
            tag.Say(window.Account!, window.Handle, pid);
        }
        Tags.IsEnabled = Shown.Count > 0;
        PlaceTags();
    }

    private static void PlaceTags()
    {
        foreach (var tag in Shown.Values)
            tag.Follow();
    }
}
