namespace BloxCode.Core;

/// <summary>Where an account's window may go: Roblox's own pages and nowhere else, so what is typed there is typed at Roblox.</summary>
public static class RobloxSite
{
    public const string Home = "https://www.roblox.com/home", SignIn = "https://www.roblox.com/login";

    public static bool IsRoblox(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0
        && (uri.IdnHost == "roblox.com" || uri.IdnHost.EndsWith(".roblox.com", StringComparison.Ordinal));

    /// <summary>A Roblox address written the old way, as in people's posts ("http://www.roblox.com/games/1"), made safe; null when it is something else.</summary>
    public static string? Secured(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == "http" && uri.IsDefaultPort
        && "https://" + uri.GetComponents(UriComponents.UserInfo | UriComponents.Host | UriComponents.PathAndQuery | UriComponents.Fragment, UriFormat.UriEscaped) is var safe && IsRoblox(safe) ? safe : null;

    /// <summary>The two other ways of signing in that Roblox's page offers, on their makers' own pages.</summary>
    public static bool IsSignInElsewhere(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0
        && uri.IdnHost is "accounts.google.com" or "appleid.apple.com";

    /// <summary>A page that may be handed to the person's own browser.</summary>
    public static bool IsWebPage(string? address) => Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" && uri!.Host.Length > 0;

    /// <summary>What Roblox's Play button asks the browser to open: the player, never Studio or another program.</summary>
    public static bool IsPlayLink(string? link) =>
        link is { Length: < 8000 } && (link.StartsWith("roblox-player:", StringComparison.OrdinalIgnoreCase) || link.StartsWith("roblox:", StringComparison.OrdinalIgnoreCase))
        && !link.Any(c => char.IsControl(c) || c is '"' or ' ');
}
