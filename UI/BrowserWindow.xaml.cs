using System.Windows;
using BloxCode.Core;
using Microsoft.Web.WebView2.Core;

namespace BloxCode.UI;

/// <summary>
/// Roblox's own site, signed in as one account. The browser (Edge's, which Windows has) keeps each account in a folder of
/// its own. The app adds nothing to the page and reads nothing from it: not the password, not the cookies. The Play button
/// makes the browser ask to open Roblox, and that link is all that is passed on, once, without being kept.
/// </summary>
public partial class BrowserWindow : Window
{
    private static readonly Dictionary<string, BrowserWindow> Shown = new();
    private readonly Account _account;
    private readonly bool _isNew;

    private BrowserWindow(Window owner, Account account, bool isNew)
    {
        (_account, _isNew) = (account, isNew);
        InitializeComponent();
        Localizer.Apply(this);
        ThemeManager.ApplyChrome(this);
        // Placed by the owner, but not owned: the two are used side by side.
        WindowStartupLocation = WindowStartupLocation.Manual;
        var screen = SystemParameters.WorkArea;
        (Width, Height) = (Math.Min(Width, screen.Width), Math.Min(Height, screen.Height));
        (Left, Top) = (Math.Clamp(owner.Left + 40, screen.Left, screen.Right - Width), Math.Clamp(owner.Top + 30, screen.Top, screen.Bottom - Height));
        Title = Who.Text = account.Nickname;
        Badge.Content = Swatch.Make(account, 28);
        Loaded += async (_, _) => await StartAsync();
        Watch.Arrived += OnArrived;
        Closed += (_, _) =>
        {
            Watch.Arrived -= OnArrived;
            Shown.Remove(account.Id);
            View.Dispose();
        };
    }

    /// <summary>Opens the account's window, or brings it forward.</summary>
    public static void Open(Window owner, Account account, bool isNew = false)
    {
        if (!Shown.TryGetValue(account.Id, out var window))
        {
            Shown[account.Id] = window = new BrowserWindow(owner, account, isNew);
            window.Show();
        }
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        window.Activate();
    }

    public static void CloseFor(Account account)
    {
        if (Shown.TryGetValue(account.Id, out var window))
            window.Close();
    }

    public static void CloseAll()
    {
        foreach (var window in Shown.Values.ToList())
            window.Close();
    }

    private async Task StartAsync()
    {
        try
        {
            var environment = await CoreWebView2Environment.CreateAsync(null, Accounts.FolderOf(_account), new CoreWebView2EnvironmentOptions { Language = L.IsPortuguese ? "pt-BR" : "en-US" });
            await View.EnsureCoreWebView2Async(environment);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            if (MessageDialog.Ask(this, L.T("One piece of Windows is missing"), L.T("Showing Roblox's page needs Microsoft Edge WebView2, which comes with Windows 11 and most of Windows 10. Microsoft gives it for free."), L.T("Open Microsoft's page"), L.T("Not now")))
                UI.Shell.Open("https://developer.microsoft.com/microsoft-edge/webview2/", this);
            Close();
            return;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or System.Runtime.InteropServices.COMException or OperationCanceledException)
        {
            if (!IsLoaded)
                return;   // Closed while it was opening.
            Logger.Error("BrowserWindow::Start", ex);
            MessageDialog.Show(this, L.T("Roblox's page didn't open"), ex.Message);
            Close();
            return;
        }
        var web = View.CoreWebView2;
        var settings = web.Settings;
        // Nothing of ours reaches the page, and the browser doesn't offer to keep passwords.
        (settings.IsWebMessageEnabled, settings.AreHostObjectsAllowed, settings.AreDevToolsEnabled, settings.IsStatusBarEnabled) = (false, false, false, false);
        (settings.IsPasswordAutosaveEnabled, settings.IsGeneralAutofillEnabled) = (false, false);
        web.NavigationStarting += (_, e) =>
        {
            // The Play button's link comes through here too, before the browser asks about it below.
            if (RobloxSite.IsRoblox(e.Uri) || RobloxSite.IsSignInElsewhere(e.Uri) || RobloxSite.IsPlayLink(e.Uri))
                return;
            e.Cancel = true;
            Elsewhere(e.Uri, e.IsUserInitiated);
        };
        web.NewWindowRequested += (_, e) =>
        {
            if (RobloxSite.IsSignInElsewhere(e.Uri))
                return;   // It answers to the page that opened it, so the browser makes that window itself, with its address on top.
            e.Handled = true;
            if (RobloxSite.IsRoblox(e.Uri))
                web.Navigate(e.Uri);
            else
                Elsewhere(e.Uri, e.IsUserInitiated);
        };
        web.SourceChanged += (_, _) => Address.Text = Uri.TryCreate(web.Source, UriKind.Absolute, out var at) ? at.Host + at.AbsolutePath : "";
        web.NavigationCompleted += (_, _) =>
        {
            Opening.Visibility = Visibility.Collapsed;
            View.Visibility = Visibility.Visible;
        };
        web.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        web.DownloadStarting += (_, e) => e.Cancel = true;   // The Roblox installer, for instance: Blox Code takes care of it.
        web.LaunchingExternalUriScheme += (_, e) =>
        {
            e.Cancel = true;   // Its own question; the answer is given here.
            if (RobloxSite.IsPlayLink(e.Uri) && RobloxSite.IsRoblox(web.Source) && (RobloxSite.IsRoblox(e.InitiatingOrigin) || string.IsNullOrEmpty(e.InitiatingOrigin)))
            {
                string link = e.Uri;
                Dispatcher.BeginInvoke(async () => await PlayAsync(link));
            }
            else
                Logger.Info("BrowserWindow::Launching", $"Not opened: a {e.Uri.Split(':')[0]} link from {e.InitiatingOrigin}");
        };
        web.Navigate(_isNew ? RobloxSite.SignIn : RobloxSite.Home);
        if (_isNew)
            Say(L.T("Sign in on Roblox's page. The app doesn't see or keep your password."));
    }

    private void Elsewhere(string address, bool asked)
    {
        if (asked && RobloxSite.IsWebPage(address))
            UI.Shell.Open(address, this);
    }

    private void Say(string? text)
    {
        MessageText.Text = text ?? "";
        Message.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task PlayAsync(string link)
    {
        await Watch.LookAsync();
        if (RobloxWindows.Waiting is { } other)
        {
            Say(other == _account ? L.T("Roblox is already opening. It may take a while if it has to update.") : L.F($"{other.Nickname}'s Roblox is still opening. Wait for it, then click Play again."));
            return;
        }
        var open = Watch.Windows;
        bool several = Accounts.Data.Several && open.Count > 0;
        if (several)
        {
            // The same account twice disconnects the first one: Roblox only takes one at a time.
            var twin = open.Where(w => w.Account == _account).ToList();
            if (twin.Count > 0)
            {
                if (!MessageDialog.Ask(this, L.F($"{_account.Nickname} is already playing"), L.T("Roblox takes one window for each account. Close that one and open this?"), L.T("Close and open"), L.T("Cancel")))
                    return;
                Say(L.T("Closing the other window…"));
                await RobloxWindows.CloseAsync(twin, TimeSpan.FromSeconds(6));
                several = open.Count > twin.Count;
            }
            var (total, free) = RobloxWindows.Memory();
            int limit = RobloxWindows.Limit(total);
            if (open.Count - twin.Count >= limit)
            {
                Say(limit == 1 ? L.T("This PC has memory for one Roblox at a time. Close the one that is open first.") : L.F($"This PC has memory for {limit} Roblox windows. Close one first."));
                return;
            }
            if (several && free < 1200L << 20)
            {
                Say(L.T("The memory is almost full, and one more Roblox could freeze the PC. Close something first."));
                return;
            }
        }
        else if (open.Count > 0)
        {
            string who = open[0].Account?.Nickname ?? L.T("another account");
            if (!MessageDialog.Ask(this, L.T("Roblox is already open"), L.F($"It is open with {who}. Close it and open with {_account.Nickname}?"), L.T("Close and open"), L.T("Cancel")))
                return;
            Say(L.T("Closing the other window…"));
            await RobloxWindows.CloseAsync(open, TimeSpan.FromSeconds(6));
        }

        RobloxWindows.Expect(_account, DateTime.UtcNow);
        switch (RobloxWindows.Launch(link, several))
        {
            case LaunchResult.Started:
                Say(L.F($"Opening Roblox as {_account.Nickname}…"));
                break;
            case LaunchResult.NeedsBloxCode:
                RobloxWindows.StopWaiting();
                Say(L.T("Several accounts at once need Blox Code 1.18 or newer installed on this PC."));
                break;
            default:
                RobloxWindows.StopWaiting();
                Say(L.T("Windows didn't open Roblox. Is it installed?"));
                break;
        }
        await Watch.LookAsync();
    }

    /// <summary>The game is on the screen: this page would only use memory it needs.</summary>
    private void OnArrived(Account account)
    {
        if (account == _account)
            Close();
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        if (View.CoreWebView2 is { CanGoBack: true } web)
            web.GoBack();
    }

    private void OnReload(object sender, RoutedEventArgs e) => View.CoreWebView2?.Reload();
    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
