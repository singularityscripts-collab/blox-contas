using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using BloxCode.Core;

namespace BloxCode.UI;

/// <summary>An account's name at the top of its Roblox window.</summary>
public partial class NameTag : Window
{
    private IntPtr _game, _me, _hook;
    private (int, int, int, int) _place;   // Where the game was the last time.
    private bool _known;
    private readonly WhenMoved _moved;     // Kept: Windows calls it for as long as this window lives.

    public NameTag()
    {
        InitializeComponent();
        _moved = (_, _, window, thing, _, _, _) =>
        {
            // Running after a window that is being dragged, it would shake behind it: away at once, and back when the game stops.
            if (window == _game && thing == 0 && IsVisible && RobloxWindows.Inside(_game) is { } now && now != _place)
                Hide();
        };
        Closed += (_, _) => { if (_hook != IntPtr.Zero) UnhookWinEvent(_hook); };
        SourceInitialized += (_, _) =>
        {
            // TRANSPARENT: clicks fall through to the game. NOACTIVATE and TOOLWINDOW: never in front, never in Alt+Tab.
            _me = new WindowInteropHelper(this).Handle;
            SetWindowLong(_me, -20, GetWindowLong(_me, -20) | 0x20 | 0x08000000 | 0x80);
        };
    }

    public void Say(Account account, IntPtr game, int pid)
    {
        if (_hook == IntPtr.Zero)
            _hook = SetWinEventHook(0x800B, 0x800B, IntPtr.Zero, _moved, pid, 0, 0);   // LOCATIONCHANGE, of that process only
        _game = game;
        if (Text.Text != account.Nickname)
            Text.Text = account.Nickname;
        Plate.Background = Swatch.Of(account);
    }

    /// <summary>Over its window and no other: in front only while the game is, and gone while it is minimized.</summary>
    public void Follow()
    {
        if (RobloxWindows.Inside(_game) is not { } inside)
        {
            if (IsVisible)
                Hide();
            _known = false;
            return;
        }
        if (_known && inside != _place)
        {
            _place = inside;
            if (IsVisible)
                Hide();
            return;
        }
        (_place, _known) = (inside, true);
        if (!IsVisible)
            Show();
        if (!GetWindowRect(_me, out var me))
            return;
        int x = inside.Left + (inside.Right - inside.Left - (me.Right - me.Left)) / 2, y = inside.Top + 6;
        bool front = GetForegroundWindow() == _game;
        // Not over everything any more, before anything else: it would stay a moment over what covers the game now.
        if (!front && (GetWindowLong(_me, -20) & 0x8) != 0)
            SetWindowPos(_me, -2, 0, 0, 0, 0, 0x1 | 0x2 | 0x10);
        var above = GetWindow(_game, 3);   // The one just over the game.
        uint still = x == me.Left && y == me.Top ? 0x2u : 0;   // NOMOVE
        if (above == _me && still != 0 && !front)
            return;
        SetWindowPos(_me, front ? -1 : above == _me ? GetWindow(_me, 3) : above, x, y, 0, 0, 0x1 | 0x10 | still);   // NOSIZE | NOACTIVATE
    }

    private struct Edges { public int Left, Top, Right, Bottom; }
    private delegate void WhenMoved(IntPtr hook, uint what, IntPtr window, int thing, int child, uint thread, uint time);

    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WhenMoved call, int pid, int thread, uint how);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint which);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Edges edges);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr window, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}

/// <summary>An account's colour, with its first letter on it.</summary>
public static class Swatch
{
    private static readonly Brush[] Brushes = Accounts.Colours.Select(c => { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); b.Freeze(); return (Brush)b; }).ToArray();

    public static Brush Of(Account account) => Brushes[account.Colour];
    public static Brush Of(int colour) => Brushes[colour];

    public static FrameworkElement Make(Account? account, double size = 36)
    {
        string letter = account is null ? "?" : new System.Globalization.StringInfo(account.Nickname).SubstringByTextElements(0, 1).ToUpperInvariant();
        return new System.Windows.Controls.Border
        {
            Width = size, Height = size, Background = account is null ? System.Windows.Media.Brushes.Gray : Of(account),
            Child = new System.Windows.Controls.TextBlock { Text = letter, Foreground = System.Windows.Media.Brushes.White, FontSize = size * 0.46, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
    }
}
