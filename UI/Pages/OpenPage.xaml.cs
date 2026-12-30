using System.Windows;
using System.Windows.Controls;
using BloxCode.Core;

namespace BloxCode.UI.Pages;

public partial class OpenPage : UserControl
{
    private readonly MainWindow _window;
    private bool _ready;

    public OpenPage(MainWindow window)
    {
        _window = window;
        InitializeComponent();
        Localizer.Apply(this);
        (Several.IsChecked, Tags.IsChecked) = (Accounts.Data.Several, Accounts.Data.NameTags);
        int limit = RobloxWindows.Limit(RobloxWindows.Memory().Total);
        SeveralRow.Description = limit == 1 ? L.T("This PC has memory for only one at a time.") : L.F($"This PC has memory for {limit} at most.");
        SeveralRow.Status(L.T("Against Roblox's rules: it may ban the accounts."), "Brush.Warning");
        _ready = true;
        Show();
        Loaded += (_, _) =>
        {
            Watch.Changed += Show;
            Show();   // What changed since it was made.
        };
        Unloaded += (_, _) => Watch.Changed -= Show;
    }

    private void Show()
    {
        using var focus = new KeepFocus(List);
        using var rows = Motion.Remake(List);
        List.Children.Clear();
        foreach (var window in Watch.Windows)
        {
            string name = window.Account?.Nickname ?? L.T("Unknown account");
            string since = window.Process.StartedAt is { } at ? L.F($"Open since {at.ToLocalTime():t}") : "";
            var line = Ui.Line(name, window.Account is null ? L.T("It wasn't opened from here, or it took too long to appear.") : window.Notice is not null ? L.T("Roblox gave an error") : since,
                Ui.Button(L.T("Show"), "Button.Secondary", () => RobloxWindows.Show(window), L.F($"Show {name}")),
                Ui.Button(L.T("Close"), "Button.Ghost", async () => await CloseAsync(new[] { window }), L.F($"Close {name}")));
            var badge = Swatch.Make(window.Account);
            badge.Margin = new Thickness(0, 0, 14, 0);
            DockPanel.SetDock(badge, Dock.Left);
            line.Children.Insert(0, badge);
            List.Children.Add(line);
        }
        Main.Description = Watch.Windows.Count == 0 ? L.T("No Roblox open. Open an account and join a game: its window shows up here.") : "";
        ArrangeButton.IsEnabled = Watch.Windows.Count > 1;
        CloseAllButton.IsEnabled = Watch.Windows.Count > 0;
        _window.RefreshStatus();
    }

    private async Task CloseAsync(IReadOnlyList<RobloxWindow> windows)
    {
        List.IsEnabled = CloseAllButton.IsEnabled = false;
        bool closed = await RobloxWindows.CloseAsync(windows, TimeSpan.FromSeconds(6));
        await Watch.LookAsync();
        List.IsEnabled = true;
        Show();
        if (!closed)
            MessageDialog.Show(_window, L.T("Roblox didn't close"), L.T("Windows didn't let this app close it. Close it with its own X."));
    }

    private async void OnArrange(object sender, RoutedEventArgs e)
    {
        var windows = Watch.Windows;
        ArrangeButton.IsEnabled = false;
        try { await Task.Run(() => RobloxWindows.Arrange(windows)); }
        finally { ArrangeButton.IsEnabled = Watch.Windows.Count > 1; }
    }

    private async void OnCloseAll(object sender, RoutedEventArgs e)
    {
        if (Watch.Windows.Count == 1 || MessageDialog.Ask(_window, L.T("Close every Roblox?"), L.T("The games close without saving what they haven't saved."), L.T("Close all"), L.T("Cancel")))
            await CloseAsync(Watch.Windows);
    }

    private void OnSeveral(object sender, RoutedEventArgs e)
    {
        if (!_ready)
            return;
        bool on = Several.IsChecked == true;
        if (on && new RiskWindow(_window, L.T("Several accounts at once"), RiskWindow.Several).ShowDialog() != true)
        {
            _ready = false;
            Several.IsChecked = false;
            _ready = true;
            return;
        }
        Accounts.Data.Several = on;
        Accounts.Save();
        if (on && RobloxWindows.BloxCode is null)
            MessageDialog.Show(_window, L.T("Blox Code is missing"), L.T("Several accounts at once need Blox Code 1.18 or newer installed on this PC."));
    }

    private void OnTags(object sender, RoutedEventArgs e)
    {
        if (!_ready)
            return;
        Accounts.Data.NameTags = Tags.IsChecked == true;
        Accounts.Save();
        Watch.RefreshTags();
    }
}
