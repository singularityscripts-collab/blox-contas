using System.Windows;
using System.Windows.Controls;
using BloxCode.Core;

namespace BloxCode.UI.Pages;

public partial class AccountsPage : UserControl
{
    private readonly MainWindow _window;

    public AccountsPage(MainWindow window)
    {
        _window = window;
        InitializeComponent();
        Localizer.Apply(this);
        Show();
        Loaded += (_, _) => Watch.Changed += Show;
        Unloaded += (_, _) => Watch.Changed -= Show;
    }

    private void Show()
    {
        List.Children.Clear();
        foreach (var account in Accounts.All)
        {
            var open = Watch.Windows.FirstOrDefault(w => w.Account == account);
            string state = open is not null ? L.T("Playing now") : account.LastOpened is { } last ? L.F($"Last opened {last:g}") : L.T("Not opened yet");
            var line = Ui.Line(account.Nickname, account.Note.Length > 0 ? $"{state}  ·  {account.Note}" : state,
                open is not null ? Ui.Button(L.T("Go to the game"), "Button.Primary", () => RobloxWindows.Show(open), L.F($"Go to {account.Nickname}'s game"))
                    : Ui.Button(L.T("Open"), "Button.Primary", () => BrowserWindow.Open(_window, account), L.F($"Open {account.Nickname}")),
                Ui.Button(L.T("Edit"), "Button.Ghost", () => Edit(account), L.F($"Edit {account.Nickname}")));
            var badge = Swatch.Make(account);
            badge.Margin = new Thickness(0, 0, 14, 0);
            DockPanel.SetDock(badge, Dock.Left);
            line.Children.Insert(0, badge);
            List.Children.Add(line);
        }
        Main.Description = Accounts.All.Count == 0 ? L.T("None yet. Add the first one: give it a nickname and sign in on Roblox's page.") : "";
        AddButton.IsEnabled = Accounts.All.Count < Accounts.Most;
        WaitingRow.Visibility = RobloxWindows.Waiting is null ? Visibility.Collapsed : Visibility.Visible;
        if (RobloxWindows.Waiting is { } waiting)
            WaitingText.Text = L.F($"Waiting for {waiting.Nickname}'s Roblox. It may take a while if it has to update.");
        _window.RefreshStatus();
    }

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        var dialog = new AccountDialog(_window, null);
        if (dialog.ShowDialog() != true)
            return;
        var account = Accounts.Add(dialog.NicknameText, dialog.NoteText, dialog.Colour);
        Show();
        BrowserWindow.Open(_window, account, isNew: true);
    }

    private async void Edit(Account account)
    {
        var dialog = new AccountDialog(_window, account);
        if (dialog.ShowDialog() != true)
            return;
        if (!dialog.Remove)
        {
            Accounts.Change(account, dialog.NicknameText, dialog.NoteText, dialog.Colour);
            Watch.RefreshTags();
            Show();
            return;
        }
        if (!MessageDialog.Ask(_window, L.F($"Remove {account.Nickname}?"), L.T("It is signed out of this PC and leaves the list. The account at Roblox stays as it is: to use it here again, sign in again."), L.T("Remove"), L.T("Cancel"), danger: true))
            return;
        BrowserWindow.CloseFor(account);
        var removing = Accounts.RemoveAsync(account);
        await Watch.LookAsync();
        Show();
        if (!await removing)
            Logger.Info("AccountsPage::Remove", "The browser still holds the folder: the next start deletes it");
    }

    private void OnStopWaiting(object sender, RoutedEventArgs e)
    {
        RobloxWindows.StopWaiting();
        Show();
    }
}
