using System.Windows;
using System.Windows.Controls;
using BloxCode.Core;

namespace BloxCode.UI.Pages;

public partial class RulesPage : UserControl
{
    private readonly MainWindow _window;

    public RulesPage(MainWindow window)
    {
        _window = window;
        InitializeComponent();
        Localizer.Apply(this);
        foreach (string point in RiskWindow.Start)
            Risk.Children.Add(Ui.Note(point));
        foreach (string point in new[]
        {
            L.T("Shows Roblox's own site, with a separate browser folder for each account."),
            L.T("Passes on the link that Roblox's Play button makes, to open the game."),
            L.T("Moves, closes and labels Roblox windows from outside, as Windows allows any program to."),
            L.T("Reads the words of the box Roblox shows when it gives an error, to tell you what happened."),
        })
            Does.Children.Add(Ui.Note(point));
        foreach (string point in new[]
        {
            L.T("It doesn't read, keep or send your password or the site's cookies."),
            L.T("It doesn't change Roblox or put anything inside it."),
            L.T("It doesn't play for you: no macros, no clicking alone, no staying in the game while you are away."),
        })
            Never.Children.Add(Ui.Note(point));
    }

    private void OnNotice(object sender, RoutedEventArgs e) => UI.Shell.Open(AppPages.Notice, _window);
}
