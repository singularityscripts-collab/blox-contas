using System.Windows;
using System.Windows.Controls;
using BloxCode.Core;

namespace BloxCode.UI;

public partial class AccountDialog : Window
{
    /// <summary>In the order of <see cref="Accounts.Colours"/>, for whoever can't see or tell them apart.</summary>
    public static readonly string[] ColourNames = { L.K("Orange"), L.K("Pink"), L.K("Purple"), L.K("Blue"), L.K("Teal"), L.K("Green"), L.K("Mustard"), L.K("Grey") };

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
                GroupName = "colour", IsChecked = i == Colour, Padding = new Thickness(6),
                Content = new Border { Width = 20, Height = 20, Background = Swatch.Of(i) }, ToolTip = L.T(ColourNames[i]),
            }.Styled("Segment");
            System.Windows.Automation.AutomationProperties.SetName(choice, L.T(ColourNames[i]));
            choice.Checked += (_, _) => Colour = colour;
            Colours.Children.Add(choice);
        }
        OnText(this, null!);
        Loaded += (_, _) => Nickname.Focus();
    }

    private void OnText(object sender, TextChangedEventArgs e) => SaveButton.IsEnabled = NicknameText.Length > 0;
    private void OnSave(object sender, RoutedEventArgs e) => DialogResult = true;
    private void OnRemove(object sender, RoutedEventArgs e) => (Remove, DialogResult) = (true, true);
}
