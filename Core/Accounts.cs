namespace BloxCode.Core;

/// <summary>An account as the person sees it. No user name, password or sign-in is in here: those stay in the browser's own folder.</summary>
public sealed class Account
{
    public string Id { get; set; } = "";
    public string Nickname { get; set; } = "";
    public string Note { get; set; } = "";
    public int Colour { get; set; }
    public DateTime? LastOpened { get; set; }
}

/// <summary>A Roblox window this app opened. The number is reused by Windows, so the start time goes with it.</summary>
public sealed record KnownWindow(int Pid, DateTime StartedAt, string Account);

public sealed class ContasData
{
    public List<Account> Accounts { get; set; } = new();
    public DateTime? UnderstoodAt { get; set; }
    public bool Several { get; set; }
    public bool NameTags { get; set; } = true;
    public List<KnownWindow> Windows { get; set; } = new();
    /// <summary>Accounts the person removed whose folder is still on this PC: the only folders the app ever deletes.</summary>
    public List<string> Removed { get; set; } = new();
}

/// <summary>Where the list came from, when its own file was lost or damaged.</summary>
public enum Recovery { None, Copy, SignIns }

public static class Accounts
{
    public const int NicknameLength = 24, NoteLength = 160, Most = 50;

    /// <summary>All readable with white text on them.</summary>
    public static readonly string[] Colours = { "#C2410C", "#B4235A", "#7C3AED", "#1D4ED8", "#0E7490", "#15803D", "#7A5C00", "#475569" };

    private static string File => Path.Combine(Paths.StateDir, "Contas.json");
    /// <summary>The same list again: only it has the nicknames and notes, which nothing else on the PC could give back.</summary>
    private static string Copy => File + ".bak";
    private static string Folders => Path.Combine(Paths.Base, "Accounts");

    public static ContasData Data { get; private set; } = new();
    public static IReadOnlyList<Account> All => Data.Accounts;

    /// <summary>The list is there, but Windows didn't let it be read. Taken for an empty one, the next change would be written over it.</summary>
    public static bool Locked { get; private set; }

    /// <summary>What the person is told about the list until they say they saw it.</summary>
    public static Recovery Recovered { get; set; }

    /// <summary>The last change is on the disk.</summary>
    public static bool Saved { get; private set; } = true;

    public static void Load()
    {
        Recovered = Recovery.None;
        (Data, var how) = Store.TryRead<ContasData>(File);
        if (how is Reading.Missing or Reading.Damaged)
        {
            (var copy, how) = Store.TryRead<ContasData>(Copy, keepDamaged: false);
            if (how == Reading.Fine)
            {
                Logger.Warn("Accounts::Load", "The list was lost or damaged: its copy is used");
                // Something went wrong here: the warning is read again, and several at once waits to be turned on again.
                (Data, copy.UnderstoodAt, copy.Several) = (copy, null, false);
                Recovered = Recovery.Copy;
            }
        }
        Locked = how == Reading.Held;
        var seen = new HashSet<string>();
        Data.Accounts = (Data.Accounts ?? new()).Where(a => a is not null && IsId(a.Id) && seen.Add(a.Id)).ToList();
        foreach (var account in Data.Accounts)
            Tidy(account);
        Data.Windows = (Data.Windows ?? new()).Where(w => w?.Account is not null).ToList();
        Data.Removed = (Data.Removed ?? new()).Where(id => IsId(id) && !seen.Contains(id)).Distinct().ToList();
    }

    public static bool Save()
    {
        Saved = !Locked && Store.Write(File, Data);
        if (Saved)
            Store.Write(Copy, Data);
        return Saved;
    }

    /// <summary>It names a folder, so nothing but what we make ourselves.</summary>
    private static bool IsId(string? id) => id is { Length: 32 } && id.All(char.IsAsciiHexDigitLower);

    private static string OneLine(string? text) => string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static void Tidy(Account account)
    {
        static string Cut(string? text, int length)
        {
            text = OneLine(text);
            return text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)].TrimEnd();
        }
        account.Nickname = Cut(account.Nickname, NicknameLength) is { Length: > 0 } name ? name : L.T("Account");
        account.Note = Cut(account.Note, NoteLength);
        account.Colour = Math.Clamp(account.Colour, 0, Colours.Length - 1);
    }

    /// <summary>Another account has this nickname. It is allowed, but on the list and over the windows they look the same.</summary>
    public static bool IsTaken(string nickname, Account? except) =>
        Data.Accounts.Any(a => a != except && a.Nickname.Equals(OneLine(nickname), StringComparison.CurrentCultureIgnoreCase));

    /// <summary>The first colour nobody has yet.</summary>
    public static int NextColour() => Enumerable.Range(0, Colours.Length).OrderBy(c => Data.Accounts.Count(a => a.Colour == c)).First();

    public static Account Add(string nickname, string note, int colour)
    {
        var account = new Account { Id = Guid.NewGuid().ToString("N"), Nickname = nickname, Note = note, Colour = colour };
        Tidy(account);
        Data.Accounts.Add(account);
        Save();
        return account;
    }

    public static void Change(Account account, string nickname, string note, int colour)
    {
        (account.Nickname, account.Note, account.Colour) = (nickname, note, colour);
        Tidy(account);
        Save();
    }

    public static Account? Find(string? id) => Data.Accounts.FirstOrDefault(a => a.Id == id);

    /// <summary>Where the browser keeps this account's sign-in, apart from the others' and from the person's own browser.</summary>
    public static string FolderOf(Account account) => Path.Combine(Folders, account.Id);

    /// <summary>Takes it off the list, and its sign-in off this PC. The browser lets go of its files a moment after it closes.</summary>
    public static async Task<bool> RemoveAsync(Account account)
    {
        if (RobloxWindows.Waiting == account)
            RobloxWindows.StopWaiting();
        Data.Accounts.Remove(account);
        Data.Windows.RemoveAll(w => w.Account == account.Id);
        Data.Removed.Add(account.Id);   // If the app closes before the end, the next start finishes it.
        Save();
        for (int i = 0; i < 20; i++)
        {
            if (await DeleteRemovedAsync(account.Id))
                return true;
            await Task.Delay(500);
        }
        return false;
    }

    private static async Task<bool> DeleteRemovedAsync(string id)
    {
        if (!await Task.Run(() => Delete(Path.Combine(Folders, id))))
            return false;
        Data.Removed.Remove(id);
        Save();
        return true;
    }

    /// <summary>Sign-ins of removed accounts that the browser was still holding. Any other folder that isn't on the list is left alone.</summary>
    public static async Task DeleteLeftOversAsync()
    {
        foreach (string id in Data.Removed.ToList())
            if (Find(id) is null)
                await DeleteRemovedAsync(id);
    }

    /// <summary>
    /// The list was lost or damaged, but the sign-ins are still here: their accounts go back to it, without the nicknames,
    /// which only the list had. How many came back.
    /// </summary>
    public static int BringBack()
    {
        if (Locked || !Directory.Exists(Folders))
            return 0;
        int count = 0;
        DirectoryInfo[] folders;
        try { folders = new DirectoryInfo(Folders).GetDirectories(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)   // Moved to a drive that isn't here now, for instance.
        {
            Logger.Warn("Accounts::BringBack", ex.Message);
            return 0;
        }
        // EBWebView is what the browser makes: without it nobody ever signed in there.
        foreach (var folder in folders.OrderBy(f => f.CreationTimeUtc))
            if (IsId(folder.Name) && Find(folder.Name) is null && !Data.Removed.Contains(folder.Name) && Directory.Exists(Path.Combine(folder.FullName, "EBWebView")))
            {
                var account = new Account { Id = folder.Name, Nickname = L.F($"Account {Data.Accounts.Count + 1}"), Note = L.T("The list lost its name. Open it to see whose it is."), Colour = NextColour() };
                Tidy(account);
                Data.Accounts.Add(account);
                count++;
            }
        if (count > 0)
        {
            Recovered = Recovery.SignIns;   // Says more than the copy's: these have no names.
            Save();
        }
        return count;
    }

    /// <summary>Every sign-in, when the app is being uninstalled. The browser may take some seconds to let go.</summary>
    public static bool DeleteAll()
    {
        for (int i = 0; i < 20; i++)
        {
            if (Delete(Folders))
                return true;
            Thread.Sleep(250);
        }
        return false;
    }

    private static bool Delete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
