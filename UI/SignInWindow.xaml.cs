using System.Windows;
using System.Windows.Media;
using BloxCode.Core;
using Microsoft.Web.WebView2.Core;

namespace BloxCode.UI;

/// <summary>
/// Google's or Apple's own sign-in, over the account's page that asked for it. It closes with that page: left to the browser,
/// its window would stay after it, holding the sign-in of an account that may have been removed.
/// </summary>
public partial class SignInWindow : Window
{
    private readonly BrowserWindow _page;
    private bool _closed;

    private SignInWindow(BrowserWindow page)
    {
        _page = page;
        InitializeComponent();
        Localizer.Apply(this);
        ThemeManager.ApplyChrome(this);
        Owner = page;
        Title = page.Title;
        var screen = SystemParameters.WorkArea;
        (Width, Height) = (Math.Min(Width, screen.Width), Math.Min(Height, screen.Height));
        Closed += (_, _) =>
        {
            _closed = true;
            View.Dispose();
        };
    }

    /// <summary>Gives the page the window it asked for. The page is told who it is, so the answer goes back to it.</summary>
    public static async Task OpenAsync(BrowserWindow page, CoreWebView2Environment browser, CoreWebView2NewWindowRequestedEventArgs request)
    {
        using var deferral = request.GetDeferral();
        var window = new SignInWindow(page);
        try
        {
            if (window.Background is SolidColorBrush { Color: var c })
                window.View.DefaultBackgroundColor = System.Drawing.Color.FromArgb(c.R, c.G, c.B);
            window.Show();
            await window.View.EnsureCoreWebView2Async(browser);
            if (window._closed)
                return;
            window.Prepare();
            request.NewWindow = window.View.CoreWebView2;
        }
        catch (Exception) when (window._closed) { }   // Closed while it was opening.
        catch (Exception ex)
        {
            Logger.Error("SignInWindow::Open", ex);
            window.Close();
            page.Say(L.T("Wait a little and open the account again. If it goes on, restart the PC."));
        }
    }

    private void Prepare()
    {
        var web = View.CoreWebView2;
        _page.Protect(web);
        web.SourceChanged += (_, _) => Address.Text = Uri.TryCreate(web.Source, UriKind.Absolute, out var at) ? at.Host + at.AbsolutePath : "";
        web.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            _page.Elsewhere(e.Uri, e.IsUserInitiated);
        };
        web.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;
        // Not from inside what the browser is still saying.
        web.WindowCloseRequested += (_, _) => Dispatcher.BeginInvoke(Close);
        web.ProcessFailed += (_, e) =>
        {
            if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited)
                Dispatcher.BeginInvoke(Close);
        };
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
