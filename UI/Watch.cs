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
    private static bool _busy;

    public static List<RobloxWindow> Windows { get; private set; } = new();
    public static event Action? Changed;
    /// <summary>The window that was being waited for is here.</summary>
    public static event Action<Account>? Arrived;

    static Watch()
    {
        Timer.Tick += async (_, _) => await LookAsync();
        Tags.Tick += (_, _) => PlaceTags();
    }

    public static void Start()
    {
        Timer.Start();
        _ = LookAsync();
        // The names are windows too: left open, they would keep the app alive.
        Application.Current.Exit += (_, _) => { Timer.Stop(); Tags.Stop(); };
    }

    public static async Task LookAsync()
    {
        if (_busy)
            return;
        _busy = true;
        try
        {
            var waiting = RobloxWindows.Waiting;
            Windows = await Task.Run(() => RobloxWindows.Look(DateTime.UtcNow));
            if (waiting is not null && RobloxWindows.Waiting is null && Windows.Any(w => w.Account == waiting))
                Arrived?.Invoke(waiting);
            string now = $"{RobloxWindows.Waiting?.Id}/{string.Join(',', Windows.Select(w => $"{w.Process.Pid}:{w.Account?.Id}:{w.Account?.Nickname}:{w.Account?.Colour}"))}";
            if (now != _last)
            {
                _last = now;
                Changed?.Invoke();
            }
            RefreshTags();
        }
        catch (Exception ex) { Logger.Error("Watch", ex); }
        finally { _busy = false; }
    }

    /// <summary>One name for each window we know, made and taken away as they come and go.</summary>
    public static void RefreshTags()
    {
        var wanted = Accounts.Data.NameTags ? Windows.Where(w => w.Account is not null && w.Handle != IntPtr.Zero).ToDictionary(w => w.Process.Pid) : new();
        foreach (var (pid, tag) in Shown.Where(s => !wanted.ContainsKey(s.Key)).ToList())
        {
            tag.Close();
            Shown.Remove(pid);
        }
        foreach (var (pid, window) in wanted)
        {
            if (!Shown.TryGetValue(pid, out var tag))
                Shown[pid] = tag = new NameTag();
            tag.Say(window.Account!, window.Handle);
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
