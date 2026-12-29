using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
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
    /// <summary>One game is opened at a time, whichever page asked for it.</summary>
    private static bool _playing;
    private bool _closed, _broken, _opening;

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
        int step = Shown.Count % 6;   // One over the other exactly, they would look like a single one.
        (Left, Top) = (Math.Clamp(owner.Left + 40 + 28 * step, screen.Left, screen.Right - Width), Math.Clamp(owner.Top + 30 + 28 * step, screen.Top, screen.Bottom - Height));
        Describe();
        Loaded += async (_, _) => await StartAsync();
        Watch.Arrived += OnArrived;
        Watch.Changed += OnChanged;
        StateChanged += (_, _) =>
        {
            // As in the main window: maximized, it goes over the edges of the screen by the width of its border.
            bool maximized = WindowState == WindowState.Maximized;
            Root.Margin = new Thickness(maximized ? 7 : 0);
            MaximizeButton.Content = maximized ? "\uE923" : "\uE922";
        };
        Closed += (_, _) =>
        {
            _closed = true;
            Watch.Arrived -= OnArrived;
            Watch.Changed -= OnChanged;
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

    /// <summary>The account has another nickname or colour.</summary>
    public static void Refresh(Account account)
    {
        if (Shown.TryGetValue(account.Id, out var window))
            window.Describe();
    }

    private void Describe()
    {
        Title = Who.Text = _account.Nickname;
        Badge.Content = Swatch.Make(_account, 28);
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
            // Until the page draws, the browser is this colour: white, it would flash.
            if (Background is SolidColorBrush { Color: var c })
                View.DefaultBackgroundColor = System.Drawing.Color.FromArgb(c.R, c.G, c.B);
            var environment = await CoreWebView2Environment.CreateAsync(null, Accounts.FolderOf(_account), new CoreWebView2EnvironmentOptions { Language = L.IsPortuguese ? "pt-BR" : "en-US" });
            await View.EnsureCoreWebView2Async(environment);
            if (_closed)
                return;
        }
        catch (Exception) when (_closed) { return; }   // Closed while it was opening.
        catch (WebView2RuntimeNotFoundException)
        {
            if (MessageDialog.Ask(this, L.T("One piece of Windows is missing"), L.T("Showing Roblox's page needs Microsoft Edge WebView2, which comes with Windows 11 and most of Windows 10. Microsoft gives it for free."), L.T("Open Microsoft's page"), L.T("Not now")))
                UI.Shell.Open("https://developer.microsoft.com/microsoft-edge/webview2/", this);
            Close();
            return;
        }
        catch (Exception ex)
        {
            Logger.Error("BrowserWindow::Start", ex);
            MessageDialog.Show(this, L.T("Roblox's page didn't open"), L.T("Wait a little and open the account again. If it goes on, restart the PC.") + "\n\n" + ex.Message);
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
            if (RobloxSite.Secured(e.Uri) is { } safe)
                web.Navigate(safe);
            else
                Elsewhere(e.Uri, e.IsUserInitiated);
        };
        web.NewWindowRequested += (_, e) =>
        {
            if (RobloxSite.IsSignInElsewhere(e.Uri))
                return;   // It answers to the page that opened it, so the browser makes that window itself, with its address on top.
            e.Handled = true;
            if (RobloxSite.IsRoblox(e.Uri))
                web.Navigate(e.Uri);
            else if (RobloxSite.Secured(e.Uri) is { } safe)
                web.Navigate(safe);
            else
                Elsewhere(e.Uri, e.IsUserInitiated);
        };
        web.SourceChanged += (_, _) =>
        {
            if (_broken)
                return;
            Address.Text = Uri.TryCreate(web.Source, UriKind.Absolute, out var at) ? at.Host + at.AbsolutePath : "";
            // What was said about the page before; how to sign in stays while that is what the page is for.
            if (!_playing && !_opening && !Address.Text.Contains("/login", StringComparison.OrdinalIgnoreCase))
                Say(null);
        };
        // The page is there to be used long before its last picture; the second is for when it doesn't load at all.
        web.DOMContentLoaded += (_, _) => Appear();
        web.NavigationCompleted += (_, _) => Appear();
        web.ProcessFailed += (_, e) =>
        {
            var kind = e.ProcessFailedKind;
            Dispatcher.BeginInvoke(() => OnFailed(kind));
        };
        web.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        web.DownloadStarting += (_, e) =>
        {
            (e.Cancel, e.Handled) = (true, true);
            Say(L.T("Nothing is downloaded from here. To install Roblox, use Blox Code or your own browser."));
        };
        web.LaunchingExternalUriScheme += (_, e) =>
        {
            e.Cancel = true;   // Its own question; the answer is given here.
            if (RobloxSite.IsPlayLink(e.Uri) && RobloxSite.IsRoblox(web.Source) && (RobloxSite.IsRoblox(e.InitiatingOrigin) || string.IsNullOrEmpty(e.InitiatingOrigin)))
            {
                string link = e.Uri;
                bool clicked = e.IsUserInitiated && !string.IsNullOrEmpty(e.InitiatingOrigin);
                Dispatcher.BeginInvoke(async () => await PlayAsync(link, clicked));
            }
            else
                Logger.Info("BrowserWindow::Launching", $"Not opened: a {e.Uri.Split(':')[0]} link");
        };
        web.Navigate(_isNew ? RobloxSite.SignIn : RobloxSite.Home);
        if (_isNew)
            Say(L.T("Sign in on Roblox's page. The app doesn't see or keep your password."));
    }

    private void Appear()
    {
        if (_closed || _broken)
            return;
        Opening.Visibility = Visibility.Collapsed;
        View.Visibility = Visibility.Visible;
    }

    /// <summary>The browser runs apart from the app, and can close by itself (little memory, for instance).</summary>
    private void OnFailed(CoreWebView2ProcessFailedKind kind)
    {
        if (_closed || _broken)
            return;
        Logger.Warn("BrowserWindow::Failed", kind.ToString());
        if (kind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive))
            return;   // It starts the others again by itself.
        if (kind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
        {
            _broken = true;
            View.Visibility = Visibility.Hidden;
        }
        Say(L.T("The page stopped working. Click Reload to open it again."));
    }

    private void Elsewhere(string address, bool asked)
    {
        if (!asked || !RobloxSite.IsWebPage(address))
            return;
        UI.Shell.Open(address, this);
        Say(L.T("That page isn't Roblox's, so it opened in your own browser."));
    }

    private void Say(string? text)
    {
        MessageText.Text = text ?? "";
        Message.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        if (text is not null)   // Said aloud to whoever listens to the screen.
            UIElementAutomationPeer.CreatePeerForElement(MessageText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private async Task PlayAsync(string link, bool clicked)
    {
        if (_closed)
            return;
        if (_playing)
        {
            Say(L.T("Roblox is already opening. It may take a while if it has to update."));   // Clicked twice.
            return;
        }
        _playing = true;
        try { await PlayOnceAsync(link, clicked); }
        finally { _playing = false; }
    }

    /// <summary>The window was closed, or the account removed, while something else was being waited for.</summary>
    private bool Gone => _closed || Accounts.Find(_account.Id) is null;

    private async Task PlayOnceAsync(string link, bool clicked)
    {
        // Some addresses of Roblox's start a game as soon as they open. Browsers ask first, and so does this.
        if (!clicked && !MessageDialog.Ask(this, L.F($"Open Roblox as {_account.Nickname}?"), L.T("The page asked to open a game without a click."), L.T("Open"), L.T("Not now")))
            return;
        await Watch.LookAsync();
        if (Gone)
            return;
        if (RobloxWindows.Waiting is { } other)
        {
            if (DateTime.UtcNow - RobloxWindows.WaitingSince < TimeSpan.FromSeconds(20))
            {
                Say(other == _account ? L.T("Roblox is already opening. It may take a while if it has to update.") : L.F($"{other.Nickname}'s Roblox is still opening. Wait for it, then click Play again."));
                return;
            }
            // It may have failed, or been cancelled in Roblox's own window: nobody tells this app.
            if (!MessageDialog.Ask(this, L.F($"{other.Nickname}'s Roblox hasn't appeared yet"), L.T("It may still be updating. If it closed or gave an error, open this one now."), L.T("Open this one"), L.T("Wait")))
                return;
            RobloxWindows.StopWaiting();
            if (Gone)
                return;
        }

        int limit = RobloxWindows.Limit(RobloxWindows.Memory().Total);
        bool together = Accounts.Data.Several && limit > 1;
        var open = Watch.Windows;
        // The same account twice disconnects the first one: Roblox only takes one at a time.
        var twin = open.Where(w => w.Account == _account).ToList();
        var closing = together ? twin : open;
        if (together && open.Count > twin.Count && !CanAddOne(open.Count - twin.Count, limit))
            return;
        if (closing.Count > 0)
        {
            string title = L.T("Roblox is already open"), question;
            if (closing.Count == twin.Count)
                (title, question) = (L.F($"{_account.Nickname} is already playing"), L.T("Roblox takes one window for each account. Close that one and open this?"));
            else if (closing.Count == 1)
            {
                string who = closing[0].Account?.Nickname ?? L.T("another account");
                question = L.F($"It is open with {who}. Close it and open with {_account.Nickname}?");
            }
            else
                question = L.F($"{closing.Count} windows of it are open. Close all of them and open with {_account.Nickname}?");
            if (Accounts.Data.Several && !together)
                question = L.T("This PC has memory for one Roblox at a time.") + " " + question;
            if (!MessageDialog.Ask(this, title, question, L.T("Close and open"), L.T("Cancel")))
                return;
            Say(L.T("Closing the other window…"));
            bool closed = await RobloxWindows.CloseAsync(closing, TimeSpan.FromSeconds(6));
            await Watch.LookAsync();
            if (Gone)
                return;
            if (!closed)
            {
                Say(L.T("The other window didn't close. Close it yourself, then click Play again."));
                return;
            }
        }
        // Counted again: the question may have been on the screen for a while.
        int left = Watch.Windows.Count;
        if (left > 0 && !together)
        {
            Say(L.T("Another Roblox opened meanwhile. Click Play again."));
            return;
        }
        if (left > 0 && !CanAddOne(left, limit))
            return;
        if (left > 0 && RobloxWindows.Memory().Free < 1200L << 20)
        {
            Say(L.T("The memory is almost full, and one more Roblox could freeze the PC. Close something first."));
            return;
        }

        RobloxWindows.Expect(_account, DateTime.UtcNow);
        var result = await Task.Run(() => RobloxWindows.Launch(link, several: left > 0));   // Windows may take seconds to find what opens it.
        _opening = result == LaunchResult.Started;
        if (!_opening && RobloxWindows.Waiting == _account)
            RobloxWindows.StopWaiting();
        if (_closed)
            return;
        Say(result switch
        {
            LaunchResult.Started => L.F($"Opening Roblox as {_account.Nickname}…"),
            LaunchResult.NeedsBloxCode => L.T("Several accounts at once need Blox Code 1.18 or newer installed on this PC."),
            _ => L.T("Windows didn't open Roblox. Is it installed?"),
        });
        await Watch.LookAsync();
    }

    /// <summary>One more beside those <paramref name="open"/>; says why not.</summary>
    private bool CanAddOne(int open, int limit)
    {
        if (open >= limit)
            Say(L.F($"This PC has memory for {limit} Roblox windows. Close one first."));
        else if (RobloxWindows.BloxCode is null)
            Say(L.T("Several accounts at once need Blox Code 1.18 or newer installed on this PC."));
        else
            return true;
        return false;
    }

    /// <summary>Nobody waits any more, and the game never came: the message can't go on saying that it is opening.</summary>
    private void OnChanged()
    {
        if (!_opening || RobloxWindows.Waiting == _account)
            return;
        _opening = false;
        Say(L.T("Roblox didn't appear. To try again, click Play."));
    }

    /// <summary>The game is on the screen: this page would only use memory it needs.</summary>
    private void OnArrived(Account account)
    {
        if (account == _account)
            Close();
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        if (!_broken && View.CoreWebView2 is { CanGoBack: true } web)
            web.GoBack();
    }

    private async void OnReload(object sender, RoutedEventArgs e)
    {
        if (!_broken)
        {
            if (View.CoreWebView2 is not { } web)
                return;   // Still opening.
            Say(null);
            web.Reload();
            return;
        }
        // The browser behind it is gone: another one, in the same place and with the same sign-in.
        Host.Children.Remove(View);
        View.Dispose();
        Host.Children.Add(View = new Microsoft.Web.WebView2.Wpf.WebView2 { Visibility = Visibility.Hidden });
        Opening.Visibility = Visibility.Visible;
        _broken = false;
        Say(null);
        await StartAsync();
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
