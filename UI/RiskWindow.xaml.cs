using System.Windows;
using BloxCode.Core;

namespace BloxCode.UI;

/// <summary>What may happen to the accounts, said before it can. It goes on only after a tick.</summary>
public partial class RiskWindow : Window
{
    public static string[] Start => new[]
    {
        L.T("Roblox doesn't make or approve this app."),
        L.T("Opening one account at a time is like signing in on another browser. Opening several at once is different: Roblox names it among the things that break its rules."),
        L.T("Roblox can suspend or ban the accounts, all of them, for good. The risk is real, and nobody here can undo a ban."),
        L.T("Don't use accounts you can't lose."),
    };

    public static string[] Several => new[]
    {
        L.T("Roblox's notice names several windows at once among the things that break its rules."),
        L.T("It can suspend or ban the accounts that are open, and others of yours too. The risk is real, and nobody here can undo a ban."),
        L.T("Don't do it with an account you can't lose."),
    };

    public RiskWindow(Window? owner, string title, string[] points)
    {
        InitializeComponent();
        Localizer.Apply(this);
        ThemeManager.ApplyChrome(this);
        if (owner is not null)
            (Owner, WindowStartupLocation) = (owner, WindowStartupLocation.CenterOwner);
        Title = AppInfo.Name;
        Heading.Text = title;
        Points.ItemsSource = points;
        MaxHeight = SystemParameters.WorkArea.Height;   // On a small screen the points scroll, and the tick stays in sight.
    }

    private void OnTick(object sender, RoutedEventArgs e) => Go.IsEnabled = Understood.IsChecked == true;
    private void OnGo(object sender, RoutedEventArgs e) => DialogResult = true;
    private void OnNotice(object sender, RoutedEventArgs e) => Shell.Open(AppPages.Notice, this);
}
