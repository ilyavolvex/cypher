namespace Cypher.Logic.Flow;

/// <summary>
/// Spots the double-tap that locks a take hands free: a clean tap of the shortcut, then a second
/// press soon after that is released quickly too. Mac counterpart: the tap half of
/// <c>TakeGesture</c>. Kept beside <see cref="Core.HoldGesture"/> rather than in it, because HoldGesture is a
/// line-for-line port of the Mac and the hold must behave exactly as before.
/// </summary>
/// <remarks>
/// Times are <see cref="Interfaces.IClock.Now"/> seconds. Only key events of the shortcut,
/// "another key went down" and "a key between taps" reach this; the flow decides what a lock means.
/// </remarks>
public sealed class DoubleTap
{
    /// <summary>The first press counts as a tap when released within this, with no other key in between.</summary>
    public const double TapMax = 0.25;
    /// <summary>The second press must go down within this after the tap's release.</summary>
    public const double GapMax = 0.4;
    /// <summary>The second press locks when released within this; held longer it is an ordinary hold.</summary>
    public const double SecondMax = 0.3;

    private double? _downAt;
    /// <summary>No other key went down since this press began.</summary>
    private bool _clean;
    /// <summary>This press followed a clean tap closely enough to be the second of a double-tap.</summary>
    private bool _second;
    /// <summary>Release time of the last press, when it was a clean tap.</summary>
    private double? _tapUpAt;

    public void Down(double now)
    {
        _second = _tapUpAt is { } up && now - up <= GapMax;
        _tapUpAt = null;
        _downAt = now;
        _clean = true;
    }

    /// <summary>Another key went down: the current press is no longer a clean tap.</summary>
    public void OtherKey() => _clean = false;

    /// <summary>
    /// Another key went down after a tap's release and before the next press: the next press
    /// cannot be the second of a double-tap. Mac: <c>TakeGesture.keyBetween</c>.
    /// </summary>
    public void KeyBetween() => _tapUpAt = null;

    /// <summary>True when this release completes a double-tap: the take should lock.</summary>
    public bool Up(double now)
    {
        if (_downAt is not { } down) return false;
        _downAt = null;
        var held = now - down;
        if (_second && _clean && held <= SecondMax)
        {
            // A third quick press must not count as the start of another double-tap.
            Reset();
            return true;
        }
        _second = false;
        _tapUpAt = _clean && held <= TapMax ? now : null;
        return false;
    }

    /// <summary>Forgets everything (Escape, a take that locked or stopped).</summary>
    public void Reset()
    {
        _downAt = null;
        _tapUpAt = null;
        _second = false;
        _clean = false;
    }
}
