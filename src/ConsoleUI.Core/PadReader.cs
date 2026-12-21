namespace ConsoleUI.Core;

[Flags]
public enum PadButton
{
    None = 0, Up = 1, Down = 2, Left = 4, Right = 8,
    Accept = 16, Back = 32, Refresh = 64, Menu = 128,
    Options = 256, PreviousTab = 512, NextTab = 1024,
    PreviousCategory = 2048, NextCategory = 4096
}

/// <summary>Turns "what is held now" into single presses, repeating held directions.</summary>
public sealed class PadReader
{
    private const long FirstDelayMs = 400;
    private const long RepeatMs = 120;
    private const PadButton Directions = PadButton.Up | PadButton.Down | PadButton.Left | PadButton.Right;

    private PadButton _previous;
    private long _nextRepeat;
    private bool _waitForRelease = true;

    /// <summary>Ignore everything until all buttons are released (e.g. when coming back from a game).</summary>
    public void Reset()
    {
        _waitForRelease = true;
        _previous = PadButton.None;
    }

    public PadButton Read(PadButton held, long nowMs)
    {
        if (_waitForRelease)
        {
            if (held == PadButton.None) _waitForRelease = false;
            return PadButton.None;
        }

        var pressed = held & ~_previous;
        if ((pressed & Directions) != 0) _nextRepeat = nowMs + FirstDelayMs;
        else if ((held & Directions) != 0 && nowMs >= _nextRepeat)
        {
            pressed |= held & Directions;
            _nextRepeat = nowMs + RepeatMs;
        }
        _previous = held;
        return pressed;
    }
}
