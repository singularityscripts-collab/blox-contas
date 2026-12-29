using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace BloxCode.UI;

/// <summary>
/// A list made again while somebody goes through it with the keyboard: the focus goes back to the button in the same place,
/// not to the top of the window.
/// </summary>
public sealed class KeepFocus : IDisposable
{
    private readonly Panel _list;
    private readonly int _at;

    public KeepFocus(Panel list)
    {
        _list = list;
        _at = list.IsKeyboardFocusWithin && Keyboard.FocusedElement is Button button ? Buttons(list).ToList().IndexOf(button) : -1;
    }

    public void Dispose()
    {
        if (_at < 0 || Buttons(_list).ToList() is not { Count: > 0 } buttons)
            return;
        _list.UpdateLayout();
        buttons[Math.Min(_at, buttons.Count - 1)].Focus();
    }

    private static IEnumerable<Button> Buttons(DependencyObject root) =>
        LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().SelectMany(c => c is Button button ? new[] { button } : Buttons(c));
}
