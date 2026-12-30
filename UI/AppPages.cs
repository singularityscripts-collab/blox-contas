using BloxCode.Core;
using BloxCode.UI.Pages;

namespace BloxCode.UI;

/// <summary>What the kit asks of Blox Contas.</summary>
public static class AppPages
{
    public const string Notice = "https://devforum.roblox.com/t/5027773";
    public const string BloxCode = "https://github.com/singularityscripts-collab/blox-code/releases/latest";

    public static IReadOnlyList<AppPage> All { get; } = new AppPage[]
    {
        new("Accounts", L.K("Accounts"), w => new AccountsPage(w)),
        new("Open", L.K("Open windows"), w => new OpenPage(w)),
        new("Rules", L.K("The risk"), w => new RulesPage(w)),
        new("Settings", L.K("Settings"), w => new SettingsPage(w), Small: true),
    };

    public static void Prepare()
    {
        Accounts.Load();
        // Windows can't delete the folder while a page is using it, and the sign-ins must not stay behind.
        Installer.BeforeUninstall = () =>
        {
            BrowserWindow.CloseAll();
            if (!Accounts.DeleteAll())
                Logger.Info("AppPages::Uninstall", "The browser still holds a sign-in: it goes with the folder");
        };
    }

    /// <summary>The first time, the risk comes before anything else.</summary>
    public static bool Handle(string[] args)
    {
        if (Accounts.Locked)
        {
            MessageDialog.Show(null, L.T("The list of accounts can't be opened now"), L.T("Another program is using the file, maybe the antivirus. Nothing was lost: open the app again in a minute."));
            return false;
        }
        if (Accounts.Data.UnderstoodAt is null)
        {
            if (new RiskWindow(null, L.T("Before you start"), RiskWindow.Start).ShowDialog() != true)
                return false;
            Accounts.Data.UnderstoodAt = DateTime.Now;
            Accounts.Save();
        }
        if (Accounts.BringBack() is > 0 and var count)
            Logger.Info("AppPages::Handle", $"{count} account(s) back on the list from their sign-ins");
        _ = Accounts.DeleteLeftOversAsync();
        Watch.Start();
        System.Windows.Application.Current.Exit += (_, _) =>
        {
            if (!Accounts.Saved)   // The disk may have room by now.
                Accounts.Save();
        };
        return true;
    }

    public static string UninstallWarning => L.T("The accounts on the list are signed out of this PC and the app is removed. Nothing happens to the accounts at Roblox.");

    public static string Status()
    {
        if (RobloxWindows.Waiting is { } account)
            return L.F($"Waiting for {account.Nickname}'s Roblox…");
        return Watch.Windows.Count switch
        {
            0 => L.T("No Roblox open."),
            1 when Watch.Windows[0].Notice is not null => L.T("Roblox gave an error"),
            1 => Watch.Windows[0].Account is { } one ? L.F($"Roblox open: {one.Nickname}.") : L.T("1 Roblox open."),
            var n => L.F($"{n} Roblox open."),
        };
    }
}
