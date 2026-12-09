using ArcaneAssist.Core.Models;

namespace ArcaneAssist.Core.Logic;

/// <summary>
/// Converts relative mouse movement into a right-stick vector. Kept free of Windows APIs
/// so its response curve, deadzone and recentring behaviour can be unit tested.
/// </summary>
public sealed class MouseStickProcessor
{
    private const double BasePixelsPerSecond = 2200.0;

    private double _smoothX;
    private double _smoothY;

    public double LastRawSpeed { get; private set; }

    public (double X, double Y) Update(double deltaX, double deltaY, double deltaSeconds, MouseSettings settings)
    {
        deltaSeconds = Math.Clamp(deltaSeconds, 0.001, 0.050);
        settings.Normalize();

        var speedX = deltaX / deltaSeconds;
        var speedY = deltaY / deltaSeconds;
        LastRawSpeed = Math.Sqrt(speedX * speedX + speedY * speedY);

        var sensitivityX = settings.SensitivityX * settings.CalibrationGain;
        var sensitivityY = settings.SensitivityY * settings.CalibrationGain;

        var x = speedX / (BasePixelsPerSecond / sensitivityX);
        var y = speedY / (BasePixelsPerSecond / sensitivityY);

        if (settings.InvertX) x = -x;
        if (settings.InvertY) y = -y;

        var magnitude = Math.Sqrt(x * x + y * y);
        if (magnitude > 1e-9)
        {
            var acceleration = 1.0 + settings.Acceleration * Math.Min(1.0, LastRawSpeed / 6000.0);
            x *= acceleration;
            y *= acceleration;
            magnitude *= acceleration;

            var curved = Math.Pow(Math.Min(magnitude, 2.0), settings.ResponseExponent);
            var curveScale = curved / magnitude;
            x *= curveScale;
            y *= curveScale;

            var afterCurve = Math.Sqrt(x * x + y * y);
            if (afterCurve <= settings.Deadzone)
            {
                x = 0;
                y = 0;
            }
            else
            {
                var deadzoneScale = (afterCurve - settings.Deadzone) / (1.0 - settings.Deadzone);
                x *= deadzoneScale / afterCurve;
                y *= deadzoneScale / afterCurve;
            }

            var clamped = Math.Sqrt(x * x + y * y);
            if (clamped > settings.MaxSpeed)
            {
                x *= settings.MaxSpeed / clamped;
                y *= settings.MaxSpeed / clamped;
            }
        }
        else
        {
            x = 0;
            y = 0;
        }

        var targetX = x;
        var targetY = y;

        if (deltaX == 0 && deltaY == 0)
        {
            if (settings.Recenter)
            {
                var recenterAlpha = 1.0 - Math.Exp(-settings.RecenterSpeed * deltaSeconds);
                _smoothX += (0 - _smoothX) * Math.Clamp(recenterAlpha, 0.0, 1.0);
                _smoothY += (0 - _smoothY) * Math.Clamp(recenterAlpha, 0.0, 1.0);
            }
        }
        else
        {
            var tau = 0.004 + settings.Smoothing * 0.15;
            var alpha = 1.0 - Math.Exp(-deltaSeconds / tau);
            _smoothX += (targetX - _smoothX) * Math.Clamp(alpha, 0.0, 1.0);
            _smoothY += (targetY - _smoothY) * Math.Clamp(alpha, 0.0, 1.0);
        }

        _smoothX = Math.Clamp(_smoothX, -1.0, 1.0);
        _smoothY = Math.Clamp(_smoothY, -1.0, 1.0);
        return (_smoothX, _smoothY);
    }

    public void Reset()
    {
        _smoothX = 0;
        _smoothY = 0;
        LastRawSpeed = 0;
    }
}
