using Microsoft.Web.WebView2.Core;

namespace BloxCode.Core;

/// <summary>What the app says over an account's page. It goes by the address and by how the page arrived, never by what is in it.</summary>
public static class PageWords
{
    /// <summary>What to do on this page; null when there is nothing to say.</summary>
    public static string? Hint(string? address, Account account, bool isNew)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var at) || !RobloxSite.IsRoblox(address))
            return null;
        // Opened for somebody who was signed in, this page means that Roblox ended it, or that nobody finished it.
        if (at.AbsolutePath.Contains("/login", StringComparison.OrdinalIgnoreCase))
            return isNew ? L.T("Sign in on Roblox's page. The app doesn't see or keep your password.")
                : L.F($"{account.Nickname} isn't signed in here. Sign in on Roblox's page: the app doesn't see or keep your password.");
        return at.AbsolutePath == "/home" ? L.F($"Choose a game and click Play on its page. Roblox opens as {account.Nickname}.") : null;
    }

    /// <summary>Why a page that failed didn't come, and what to do about it; null when it says so itself.</summary>
    /// <param name="status">Roblox's answer; 0 when there was none.</param>
    public static string? Trouble(int status, CoreWebView2WebErrorStatus error) => status switch
    {
        403 => L.T("Roblox's site refused to open this page (error 403). If the page doesn't say what to do, wait some minutes and click Reload."),
        429 => L.T("Roblox's site asked for a pause (error 429): too many tries in a short time. Wait some minutes, then click Reload."),
        >= 500 => L.F($"Roblox's site is having trouble (error {status}). Wait a little, then click Reload."),
        > 0 => null,
        // Not ConnectionAborted nor OperationCanceled: so ends a page left for another one, and a click on Play.
        _ => error is CoreWebView2WebErrorStatus.Unknown or CoreWebView2WebErrorStatus.HostNameNotResolved or CoreWebView2WebErrorStatus.Disconnected or CoreWebView2WebErrorStatus.CannotConnect
            or CoreWebView2WebErrorStatus.ServerUnreachable or CoreWebView2WebErrorStatus.Timeout or CoreWebView2WebErrorStatus.ConnectionReset
            ? L.T("Roblox's site didn't answer. Check the internet connection, then click Reload.") : null,
    };
}
