using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ConsoleUI.Core;

namespace ConsoleUI.Shell;

// On-screen keyboard: typing with the controller (or the real keyboard) for names and passwords.
public partial class MainWindow
{
    private static readonly string[] KbRows = ["1234567890", "qwertyuiop", "asdfghjkl-", "zxcvbnm.@_"];

    private string _kbText = "";
    private bool _kbShift, _kbSecret, _kbReveal, _kbAllowEmpty;
    private Action<string>? _kbDone;
    private int _kbRow, _kbCol;
    private List<List<(string Label, Action Press)>> _kbKeys = [];

    private bool KbOpen => KbLayer.Visibility == Visibility.Visible;

    /// <summary>Opens the keyboard. The text goes to done when the person presses OK.</summary>
    private void AskText(string title, bool secret, bool allowEmpty, Action<string> done)
    {
        _kbText = "";
        _kbShift = false;
        _kbReveal = false;
        _kbSecret = secret;
        _kbAllowEmpty = allowEmpty;
        _kbDone = done;
        _kbRow = 1;
        _kbCol = 0;
        KbTitle.Text = title;
        KbHint.Text = "A type   ·   X delete   ·   Y shift   ·   B cancel   ·   ☰ done";
        KbLayer.Visibility = Visibility.Visible;
        PaintKeyboard();
    }

    private string KbChar(char c)
    {
        if (!_kbShift) return c.ToString();
        if (char.IsLetter(c)) return char.ToUpperInvariant(c).ToString();
        var at = "1234567890".IndexOf(c);
        return at >= 0 ? "!@#$%^&*()"[at].ToString() : c.ToString();
    }

    private void PaintKeyboard()
    {
        KbText.Text = (_kbSecret && !_kbReveal ? new string('•', _kbText.Length) : _kbText) + "▏";
        KbKeys.Children.Clear();
        _kbKeys = [];
        for (var r = 0; r <= KbRows.Length; r++)
        {
            var keys = new List<(string Label, Action Press)>();
            if (r < KbRows.Length)
            {
                foreach (var ch in KbRows[r])
                {
                    var label = KbChar(ch);
                    keys.Add((label, () => KbType(label)));
                }
            }
            else
            {
                keys.Add(("⇧ Shift", () => _kbShift = !_kbShift));
                keys.Add(("Space", () => KbType(" ")));
                keys.Add(("⌫", KbBackspace));
                if (_kbSecret) keys.Add((_kbReveal ? "Hide" : "Show", () => _kbReveal = !_kbReveal));
                keys.Add(("Cancel", KbCancel));
                keys.Add(("OK", KbSubmit));
            }
            _kbKeys.Add(keys);

            var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 10) };
            for (var c = 0; c < keys.Count; c++)
            {
                var (label, press) = keys[c];
                var focused = r == _kbRow && c == _kbCol;
                var lit = label == "⇧ Shift" && _kbShift;
                var key = new Border
                {
                    Width = r < KbRows.Length ? 100 : label == "Space" ? 340 : 150, Height = 76, Margin = new Thickness(5, 0, 5, 0),
                    CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(3), Cursor = Cursors.Hand,
                    BorderBrush = focused ? Theme("Selection") : Brushes.Transparent,
                    Background = new SolidColorBrush(lit ? Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)),
                    Child = new TextBlock
                    {
                        Text = label, FontSize = 28, Foreground = Theme("Text"),
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                    }
                };
                var row = r;
                var col = c;
                key.MouseLeftButtonUp += (_, _) =>
                {
                    _kbRow = row;
                    _kbCol = col;
                    press();
                    if (KbOpen) PaintKeyboard();
                };
                line.Children.Add(key);
            }
            KbKeys.Children.Add(line);
        }
    }

    private void KbType(string s)
    {
        if (_kbText.Length >= 63) return;
        _kbText += s;
        _kbShift = false; // one capital at a time, like a phone
    }

    private void KbBackspace()
    {
        if (_kbText.Length > 0) _kbText = _kbText[..^1];
    }

    private void KbCancel()
    {
        KbLayer.Visibility = Visibility.Collapsed;
        _kbText = "";
        _kbDone = null;
    }

    private void KbSubmit()
    {
        if (_kbText.Length == 0 && !_kbAllowEmpty) return;
        var text = _kbText;
        var done = _kbDone;
        KbCancel();
        done?.Invoke(text);
    }

    private void KbMoveRow(int by)
    {
        var fraction = (_kbCol + 0.5) / _kbKeys[_kbRow].Count;
        _kbRow = Math.Clamp(_kbRow + by, 0, _kbKeys.Count - 1);
        _kbCol = Math.Min(_kbKeys[_kbRow].Count - 1, (int)(fraction * _kbKeys[_kbRow].Count));
    }

    private void ActKeyboard(PadButton button)
    {
        if (_kbKeys.Count == 0) return;
        switch (button)
        {
            case PadButton.Left: _kbCol = (_kbCol + _kbKeys[_kbRow].Count - 1) % _kbKeys[_kbRow].Count; break;
            case PadButton.Right: _kbCol = (_kbCol + 1) % _kbKeys[_kbRow].Count; break;
            case PadButton.Up: KbMoveRow(-1); break;
            case PadButton.Down: KbMoveRow(1); break;
            case PadButton.Accept:
                _kbKeys[_kbRow][_kbCol].Press();
                if (!KbOpen) return;
                break;
            case PadButton.Options: KbBackspace(); break;
            case PadButton.Refresh: _kbShift = !_kbShift; break;
            case PadButton.Back: KbCancel(); return;
            case PadButton.Menu: KbSubmit(); return;
            default: return;
        }
        PaintKeyboard();
    }

    /// <summary>Real keyboard while the on-screen one is open: arrows move, Enter is OK, Esc cancels; letters arrive as text.</summary>
    private void KbPhysicalKey(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Up: e.Handled = true; ActKeyboard(PadButton.Up); break;
            case Key.Down: e.Handled = true; ActKeyboard(PadButton.Down); break;
            case Key.Left: e.Handled = true; ActKeyboard(PadButton.Left); break;
            case Key.Right: e.Handled = true; ActKeyboard(PadButton.Right); break;
            case Key.Enter: e.Handled = true; KbSubmit(); break;
            case Key.Escape: e.Handled = true; KbCancel(); break;
            case Key.Back: e.Handled = true; KbBackspace(); PaintKeyboard(); break;
        }
    }

    private void OnTextTyped(object sender, TextCompositionEventArgs e)
    {
        if (!KbOpen || e.Text.Length == 0 || char.IsControl(e.Text[0])) return;
        KbType(e.Text);
        PaintKeyboard();
        e.Handled = true;
    }
}
