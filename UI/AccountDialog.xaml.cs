using System.Windows;
using System.Windows.Controls;
using BloxCode.Core;

namespace BloxCode.UI;

public partial class AccountDialog : Window
{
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
                Content = new Border { Width = 20, Height = 20, Background = Swatch.Of(i) },
            }.Styled("Segment");
            System.Windows.Automation.AutomationProperties.SetName(choice, L.F($"Colour {i + 1}"));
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
