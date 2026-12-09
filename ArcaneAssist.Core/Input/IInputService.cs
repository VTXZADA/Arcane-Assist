using ArcaneAssist.Core.Models;

namespace ArcaneAssist.Core.Input;

public sealed record KeyboardCaptureResult(int? VirtualKey, bool Cancelled)
{
    public static KeyboardCaptureResult Cancel() => new(null, true);
}

public sealed record MouseCaptureResult(MouseControl? Control, bool Cancelled)
{
    public static MouseCaptureResult Cancel() => new(null, true);
}

public sealed record HotkeyCaptureResult(HotkeyBinding? Binding, bool Cancelled)
{
    public static HotkeyCaptureResult Cancel() => new(null, true);
}

public interface IInputService
{
    event Action<ControllerFrame>? FrameReady;
    event Action<HotkeyAction>? HotkeyPressed;
    event Action<string>? Fault;

    ControllerFrame CurrentFrame { get; }
    bool IsRunning { get; }
    bool KeyboardHookOperational { get; }
    bool MouseHookOperational { get; }
    bool RawMouseOperational { get; }
    bool IsEmulationActive { get; }
    double CurrentMouseSpeed { get; }

    void Start(Profile profile);
    void Stop();
    void ApplyProfile(Profile profile);
    void SetEmulationActive(bool active);
    void SetTextInputMode(bool enabled);

    void CaptureNextKeyboardKey(Action<KeyboardCaptureResult> callback);
    void CaptureNextMouseControl(Action<MouseCaptureResult> callback);
    void CaptureNextHotkey(Action<HotkeyCaptureResult> callback);
    void CancelCapture();
    void ResetCalibrationPeak();
    double GetCalibrationPeakSpeed();
}
