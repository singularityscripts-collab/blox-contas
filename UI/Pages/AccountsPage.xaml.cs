using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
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
        EventHandler back = (_, _) => ShowMissing();   // Roblox may have been installed meanwhile.
        Loaded += (_, _) =>
        {
            Watch.Changed += Show;
            window.Activated += back;
            ShowMissing();
            Show();   // What changed since it was made.
        };
        Unloaded += (_, _) =>
        {
            Watch.Changed -= Show;
            window.Activated -= back;
        };
        RecoveredText.Text = Accounts.Recovered switch
        {
            Recovery.Copy => L.T("The list of accounts was lost or damaged, so its copy is in use. Everyone still has their sign-in, but see if the last thing you changed is here."),
            Recovery.SignIns => L.T("The list of accounts was lost. The accounts are back with their sign-ins, but without the names and notes: open each one to see whose it is."),
            _ => "",
        };
        Motion.Show(RecoveredBox, Accounts.Recovered != Recovery.None);
    }

    private void ShowMissing() => Motion.Show(MissingBox, RobloxWindows.IsMissing);

    private void OnGetBloxCode(object sender, RoutedEventArgs e) => UI.Shell.Open(AppPages.BloxCode, _window);

    private void OnRecoveredSeen(object sender, RoutedEventArgs e)
    {
        Accounts.Recovered = Recovery.None;
        Motion.Show(RecoveredBox, false);
    }

    private void Show()
    {
        using var focus = new KeepFocus(List);
        using var rows = Motion.Remake(List);
        List.Children.Clear();
        foreach (var account in Accounts.All)
        {
            var open = Watch.Windows.LastOrDefault(w => w.Account == account);
            bool error = open?.Notice is not null;
            string state = error ? L.T("Roblox gave an error") : open is not null ? L.T("Playing now") : RobloxWindows.Waiting == account ? L.T("Opening Roblox…") : account.LastOpened is { } last ? L.F($"Last opened {last:g}") : L.T("Not opened yet");
            var line = Ui.Line(account.Nickname, account.Note.Length > 0 ? $"{state}  ·  {account.Note}" : state,
                error ? Ui.Button(L.T("See the error"), "Button.Secondary", () => RobloxWindows.Show(open!), L.F($"See the error of {account.Nickname}'s Roblox"))
                    : open is not null ? Ui.Button(L.T("Go to the game"), "Button.Primary", () => RobloxWindows.Show(open), L.F($"Go to {account.Nickname}'s game"))
                    : Ui.Button(L.T("Choose a game"), "Button.Primary", () => BrowserWindow.Open(_window, account), L.F($"Choose a game for {account.Nickname}")),
                Ui.Button(L.T("Edit"), "Button.Ghost", () => Edit(account), L.F($"Edit {account.Nickname}")));
            // What is happening now stands out from the note after it.
            if ((open is not null || RobloxWindows.Waiting == account) && ((StackPanel)line.Children[1]).Children[1] is TextBlock words)
            {
                words.Text = "";
                var now = new Run(state) { FontWeight = Ui.Strong };
                now.SetResourceReference(TextElement.ForegroundProperty, open is not null && !error ? "Brush.Success" : "Brush.Warning");
                words.Inlines.Add(now);
                if (account.Note.Length > 0)
                    words.Inlines.Add(new Run($"  ·  {account.Note}"));
            }
            var badge = Swatch.Make(account);
            badge.Margin = new Thickness(0, 0, 14, 0);
            DockPanel.SetDock(badge, Dock.Left);
            line.Children.Insert(0, badge);
            line.Tag = account;   // Its name may change.
            List.Children.Add(line);
        }
        Empty.Visibility = Accounts.All.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        AddButton.IsEnabled = Accounts.All.Count < Accounts.Most;
        Motion.Show(WaitingRow, RobloxWindows.Waiting is not null, atOnce: true);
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
        CheckSaved();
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
            BrowserWindow.Refresh(account);
            Show();
            CheckSaved();
            return;
        }
        if (!MessageDialog.Ask(_window, L.F($"Remove {account.Nickname}?"), L.T("It is signed out of this PC and leaves the list. The account at Roblox stays as it is: to use it here again, sign in again."), L.T("Remove"), L.T("Cancel"), danger: true))
            return;
        BrowserWindow.CloseFor(account);
        var removing = Accounts.RemoveAsync(account);
        await Watch.LookAsync();
        Show();
        if (await removing)
        {
            CheckSaved();
            return;
        }
        Logger.Info("AccountsPage::Remove", "The browser still holds the folder: the next start deletes it");
        MessageDialog.Show(_window, L.T("Almost removed"), L.F($"{account.Nickname} left the list, but Windows is still using part of the sign-in. It is deleted the next time this app opens."));
    }

    private void CheckSaved()
    {
        if (!Accounts.Saved)
            MessageDialog.Show(_window, L.T("The list couldn't be saved"), L.T("Windows didn't let the app write its file. Check if the disk is full: closing the app now loses this change."));
    }

    private void OnStopWaiting(object sender, RoutedEventArgs e)
    {
        RobloxWindows.StopWaiting();
        Show();
    }
}
