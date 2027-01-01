using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace LinuxCommanderEx.Tui.Infrastructure;

/// <summary>
/// Terminals with the kitty keyboard protocol, e.g. newer versions of Windows Terminal, report the keys of the numeric
/// keypad with their own codes. Terminal.Gui does not know them and would insert them as unreadable characters.
/// This class replaces them with the normal keys.
/// </summary>
public static class KeypadKeys
{
  // See "Functional key definitions" in https://sw.kovidgoyal.net/kitty/keyboard-protocol/
  private const uint First = 57399;

  private static readonly Key[] Keys =
  [
    new('0'), new('1'), new('2'), new('3'), new('4'), new('5'), new('6'), new('7'), new('8'), new('9'),
    new('.'), new('/'), new('*'), new('-'), new('+'), Key.Enter, new('='), new(','),
    Key.CursorLeft, Key.CursorRight, Key.CursorUp, Key.CursorDown, Key.PageUp, Key.PageDown, Key.Home, Key.End,
    Key.InsertChar, Key.Delete
  ];

  public static void Translate(IApplication app) =>
    app.Keyboard.KeyDown += (_, key) =>
    {
      if (GetNormalKey(key) is not { } normalKey) return;

      key.Handled = true;
      app.Keyboard.RaiseKeyDownEvent(normalKey);
    };

  private static Key? GetNormalKey(Key key)
  {
    var index = (uint)key.NoShift.NoCtrl.NoAlt.KeyCode - First;
    if (index >= Keys.Length) return null;

    // The decimal separator depends on the keyboard layout
    var normalKey = key.AssociatedText is { Length: 1 } text && !char.IsControl(text[0]) ? new Key(text[0]) : new Key(Keys[index]);
    if (key.IsShift) normalKey = normalKey.WithShift;
    if (key.IsCtrl) normalKey = normalKey.WithCtrl;
    if (key.IsAlt) normalKey = normalKey.WithAlt;
    return normalKey;
  }
}
