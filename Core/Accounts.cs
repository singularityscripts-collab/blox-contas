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
}

public static class Accounts
{
    public const int NicknameLength = 24, NoteLength = 160, Most = 50;

    /// <summary>All readable with white text on them.</summary>
    public static readonly string[] Colours = { "#C2410C", "#B4235A", "#7C3AED", "#1D4ED8", "#0E7490", "#15803D", "#7A5C00", "#475569" };

    private static string File => Path.Combine(Paths.StateDir, "Contas.json");
    private static string Folders => Path.Combine(Paths.Base, "Accounts");

    public static ContasData Data { get; private set; } = new();
    public static IReadOnlyList<Account> All => Data.Accounts;

    public static void Load()
    {
        Data = Store.Read<ContasData>(File);
        var seen = new HashSet<string>();
        Data.Accounts = (Data.Accounts ?? new()).Where(a => a is not null && IsId(a.Id) && seen.Add(a.Id)).ToList();
        foreach (var account in Data.Accounts)
            Tidy(account);
        Data.Windows = (Data.Windows ?? new()).Where(w => w?.Account is not null).ToList();
    }

    public static bool Save() => Store.Write(File, Data);

    /// <summary>It names a folder, so nothing but what we make ourselves.</summary>
    private static bool IsId(string? id) => id is { Length: 32 } && id.All(char.IsAsciiHexDigitLower);

    private static void Tidy(Account account)
    {
        static string Cut(string? text, int length)
        {
            text = string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)].TrimEnd();
        }
        account.Nickname = Cut(account.Nickname, NicknameLength) is { Length: > 0 } name ? name : L.T("Account");
        account.Note = Cut(account.Note, NoteLength);
        account.Colour = Math.Clamp(account.Colour, 0, Colours.Length - 1);
    }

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
        Data.Accounts.Remove(account);
        Data.Windows.RemoveAll(w => w.Account == account.Id);
        Save();
        for (int i = 0; i < 20; i++)
        {
            if (Delete(FolderOf(account)))
                return true;
            await Task.Delay(500);
        }
        return false;   // The next start does it.
    }

    /// <summary>Sign-ins of accounts that are no longer on the list.</summary>
    public static void DeleteLeftOvers()
    {
        // With no list at all, it may be the list that was lost: better to leave things than to sign everyone out.
        if (!System.IO.File.Exists(File) || System.IO.File.Exists(File + ".damaged") || !Directory.Exists(Folders))
            return;
        foreach (string folder in Directory.GetDirectories(Folders))
            if (IsId(Path.GetFileName(folder)) && Find(Path.GetFileName(folder)) is null)
                Delete(folder);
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
