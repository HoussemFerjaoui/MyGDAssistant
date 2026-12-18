namespace GrimDawnCompanion.Core;

// A key that switches a gameplay assist on and off while Grim Dawn has focus.
// Windows virtual-key codes, independent of WPF. Modifier bits: Alt=1, Ctrl=2, Shift=4.
// Unlike a bookmark hotkey it needs no modifier: the toggle is pressed often during play and is undone by a second press.
public sealed record AssistHotkey(int Key, int Modifiers)
{
    public const int MouseSide1 = 0x05, MouseSide2 = 0x06;

    public void Validate()
    {
        if (Modifiers is < 0 or > 7 || !(Key is >= 0x41 and <= 0x5A or >= 0x30 and <= 0x39 or >= 0x70 and <= 0x7B or
            >= 0x60 and <= 0x69 or MouseSide1 or MouseSide2))
            throw new InvalidDataException("Use a letter, number, F1–F12, numpad number or mouse side button, alone or with Ctrl, Alt or Shift.");
    }

    // Modifiers held beyond the assigned ones are ignored, so the toggle still works while Shift is held to attack in place.
    public bool Matches(int heldModifiers) => (heldModifiers & Modifiers) == Modifiers;

    public override string ToString() =>
        ((Modifiers & 2) != 0 ? "Ctrl+" : "") + ((Modifiers & 1) != 0 ? "Alt+" : "") + ((Modifiers & 4) != 0 ? "Shift+" : "") +
        Key switch
        {
            MouseSide1 => "Mouse4",
            MouseSide2 => "Mouse5",
            >= 0x70 => $"F{Key - 0x6F}",
            >= 0x60 => $"Num{Key - 0x60}",
            _ => ((char)Key).ToString()
        };
}
