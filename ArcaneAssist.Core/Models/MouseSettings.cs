namespace ArcaneAssist.Core.Models;

public sealed class MouseSettings
{
    public double SensitivityX { get; set; } = 1.0;
    public double SensitivityY { get; set; } = 1.0;

    /// <summary>1.0 is linear. Values above 1 soften small movements.</summary>
    public double ResponseExponent { get; set; } = 1.0;

    /// <summary>Radial deadzone in the 0..0.5 range.</summary>
    public double Deadzone { get; set; } = 0.04;

    /// <summary>0 = raw, 0.9 = heavily smoothed.</summary>
    public double Smoothing { get; set; } = 0.30;

    public double MaxSpeed { get; set; } = 1.0;
    public double Acceleration { get; set; } = 0.0;
    public bool InvertX { get; set; }
    public bool InvertY { get; set; }
    public bool Recenter { get; set; } = true;

    /// <summary>How quickly the right stick returns to centre when the mouse stops.</summary>
    public double RecenterSpeed { get; set; } = 12.0;

    /// <summary>Result of the built-in movement calibration wizard.</summary>
    public double CalibrationGain { get; set; } = 1.0;

    public MouseSettings Clone() => (MouseSettings)MemberwiseClone();

    public void Normalize()
    {
        SensitivityX = Math.Clamp(SensitivityX, 0.10, 3.00);
        SensitivityY = Math.Clamp(SensitivityY, 0.10, 3.00);
        ResponseExponent = Math.Clamp(ResponseExponent, 0.50, 2.50);
        Deadzone = Math.Clamp(Deadzone, 0.0, 0.50);
        Smoothing = Math.Clamp(Smoothing, 0.0, 0.95);
        MaxSpeed = Math.Clamp(MaxSpeed, 0.10, 1.00);
        Acceleration = Math.Clamp(Acceleration, 0.0, 2.00);
        RecenterSpeed = Math.Clamp(RecenterSpeed, 1.0, 30.0);
        CalibrationGain = Math.Clamp(CalibrationGain, 0.25, 4.00);
    }
}
