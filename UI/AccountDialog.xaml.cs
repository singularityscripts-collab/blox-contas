using System.Windows;
using System.Windows.Controls;
using BloxCode.Core;

namespace BloxCode.UI;

public partial class AccountDialog : Window
{
    /// <summary>In the order of <see cref="Accounts.Colours"/>, for whoever can't see or tell them apart.</summary>
    public static readonly string[] ColourNames = { L.K("Orange"), L.K("Pink"), L.K("Purple"), L.K("Blue"), L.K("Teal"), L.K("Green"), L.K("Mustard"), L.K("Grey") };

    private readonly Account? _account;
    private readonly string _help;

    public string NicknameText => Nickname.Text.Trim();
    public string NoteText => Note.Text;
    public int Colour { get; private set; }
    public bool Remove { get; private set; }

    public AccountDialog(Window owner, Account? account)
    {
        InitializeComponent();
        Localizer.Apply(this);
        ThemeManager.ApplyChrome(this);
        Owner = owner;
        (_account, _help) = (account, NicknameHelp.Text);
        Title = Heading.Text = account is null ? L.T("Add account") : L.T("Edit account");
        (Nickname.MaxLength, Note.MaxLength) = (Accounts.NicknameLength, Accounts.NoteLength);
        (Nickname.Text, Note.Text, Colour) = (account?.Nickname ?? "", account?.Note ?? "", account?.Colour ?? Accounts.NextColour());
        SaveButton.Content = account is null ? L.T("Continue") : L.T("Save");
        RemoveButton.Visibility = account is null ? Visibility.Collapsed : Visibility.Visible;
        for (int i = 0; i < Accounts.Colours.Length; i++)
        {
            int colour = i;
            var choice = new RadioButton
            {
                GroupName = "colour", IsChecked = i == Colour, Style = (Style)Resources["Colour"],
                Content = new StyleBox { Background = Swatch.Of(i) }, ToolTip = L.T(ColourNames[i]),
            };
            System.Windows.Automation.AutomationProperties.SetName(choice, L.T(ColourNames[i]));
            choice.Checked += (_, _) => Colour = colour;
            Colours.Children.Add(choice);
        }
        OnText(this, null!);
        Nickname.CaretIndex = Nickname.Text.Length;
        Loaded += (_, _) => Nickname.Focus();
    }

    private void OnText(object sender, TextChangedEventArgs e)
    {
        SaveButton.IsEnabled = NicknameText.Length > 0;
        string help = Accounts.IsTaken(NicknameText, _account) ? L.T("Another account already has this nickname.") : _help;
        if (_help is null || NicknameHelp.Text == help)
            return;   // Still being made, or nothing new to say.
        NicknameHelp.Text = help;
        NicknameHelp.SetResourceReference(ForegroundProperty, help == _help ? "Brush.TextMuted" : "Brush.Warning");
        NicknameHelp.Announce();
    }

    private void OnSave(object sender, RoutedEventArgs e) => DialogResult = true;
    private void OnRemove(object sender, RoutedEventArgs e) => (Remove, DialogResult) = (true, true);
}
