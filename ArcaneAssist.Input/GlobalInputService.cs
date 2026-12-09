using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using ArcaneAssist.Core.Emulation;
using ArcaneAssist.Core.Input;
using ArcaneAssist.Core.Logic;
using ArcaneAssist.Core.Models;
using ArcaneAssist.Core.Services;

namespace ArcaneAssist.Input;

/// <summary>
/// Owns the low-level hooks, raw mouse listener, global hotkeys and the 125 Hz frame generator.
/// All Windows input APIs run on dedicated threads; the UI never performs low-level work.
/// </summary>
public sealed class GlobalInputService : IInputService
{
    private const int FrameIntervalMs = 8;
    private const int HotkeyDebounceMs = 320;
    private const int WheelPulseMs = 130;

    private readonly IAppLogger _logger;
    private readonly object _lifecycleGate = new();
    private readonly object _captureGate = new();
    private readonly ManualResetEventSlim _hookReady = new(false);
    private readonly ManualResetEventSlim _frameStop = new(false);
    private readonly MouseStickProcessor _mouseProcessor = new();

    private CompiledInputConfiguration? _config;
    private Thread? _hookThread;
    private Thread? _frameThread;
    private uint _hookThreadId;
    private IntPtr _keyboardHook;
    private IntPtr _mouseHook;
    private NativeMethods.LowLevelKeyboardProc? _keyboardProc;
    private NativeMethods.LowLevelMouseProc? _mouseProc;
    private RawInputWindow? _rawInputWindow;

    private int _running;
    private int _emulationActive;
    private int _textInputMode;
    private int _resetProcessor;
    private int _keyboardOperational;
    private int _mouseOperational;
    private int _rawMouseOperational;
    private int _rawInputSeen;

    private FrameSnapshot _currentFrame = new(ControllerFrame.Neutral);
    private long _mouseSpeedBits;
    private long _calibrationPeakBits;

    private int _mouseDx;
    private int _mouseDy;
    private int _hasHookPoint;
    private int _lastHookX;
    private int _lastHookY;

    private readonly long[] _wheelPulseUntil = new long[7];

    private readonly HashSet<int> _suppressedKeys = new();
    private readonly HashSet<MouseControl> _suppressedMouse = new();
    private readonly HashSet<int> _hotkeyDownKeys = new();
    private readonly HashSet<int> _downKeys = new();
    private readonly HashSet<MouseControl> _downMouseControls = new();
    private readonly object _inputStateGate = new();
    private long _lastActivate;
    private long _lastDeactivate;

    private CaptureMode _captureMode;
    private Action<KeyboardCaptureResult>? _keyboardCapture;
    private Action<MouseCaptureResult>? _mouseCapture;
    private Action<HotkeyCaptureResult>? _hotkeyCapture;

    public GlobalInputService(IAppLogger logger)
    {
        _logger = logger;
    }

    public event Action<ControllerFrame>? FrameReady;
    public event Action<HotkeyAction>? HotkeyPressed;
    public event Action<string>? Fault;

    public ControllerFrame CurrentFrame => Volatile.Read(ref _currentFrame).Frame;
    public bool IsRunning => Volatile.Read(ref _running) == 1;
    public bool KeyboardHookOperational => Volatile.Read(ref _keyboardOperational) == 1;
    public bool MouseHookOperational => Volatile.Read(ref _mouseOperational) == 1;
    public bool RawMouseOperational => Volatile.Read(ref _rawMouseOperational) == 1;
    public bool IsEmulationActive => Volatile.Read(ref _emulationActive) == 1;
    public double CurrentMouseSpeed => BitConverter.Int64BitsToDouble(Interlocked.Read(ref _mouseSpeedBits));

    public void Start(Profile profile)
    {
        lock (_lifecycleGate)
        {
            if (Volatile.Read(ref _running) == 1)
            {
                ApplyProfile(profile);
                return;
            }

            _config = CompiledInputConfiguration.Compile(profile);
            _hookReady.Reset();
            _frameStop.Reset();
            _mouseProcessor.Reset();
            ResetInputState();
            _rawInputSeen = 0;
            Volatile.Write(ref _running, 1);

            _hookThread = new Thread(HookThreadMain)
            {
                IsBackground = true,
                Name = "ArcaneAssist.InputHooks"
            };
            _hookThread.Start();

            if (!_hookReady.Wait(TimeSpan.FromSeconds(3)))
            {
                RaiseFault("Tempo esgotado ao instalar os ganchos de entrada do Windows.");
            }

            _frameThread = new Thread(FrameLoop)
            {
                IsBackground = true,
                Name = "ArcaneAssist.FrameLoop",
                Priority = ThreadPriority.AboveNormal
            };
            _frameThread.Start();

            _logger.Info("Serviço de entrada iniciado.");
        }
    }

    public void Stop()
    {
        lock (_lifecycleGate)
        {
            if (Volatile.Read(ref _running) == 0 && _hookThread is null && _frameThread is null) return;
            Volatile.Write(ref _running, 0);
            _frameStop.Set();

            if (_hookThreadId != 0)
                NativeMethods.PostThreadMessage(_hookThreadId, NativeMethods.WM_QUIT, IntPtr.Zero, IntPtr.Zero);

            try { _frameThread?.Join(2000); } catch { }
            try { _hookThread?.Join(2500); } catch { }

            _frameThread = null;
            _hookThread = null;
            _hookThreadId = 0;
            CancelCaptureCore(invokeCallbacks: true);
            ResetInputState();
            Interlocked.Exchange(ref _currentFrame, new FrameSnapshot(ControllerFrame.Neutral));
            SetMouseSpeed(0);
            _logger.Info("Serviço de entrada encerrado.");
        }
    }

    public void ApplyProfile(Profile profile)
    {
        var compiled = CompiledInputConfiguration.Compile(profile);
        var previous = Interlocked.Exchange(ref _config, compiled);
        Interlocked.Exchange(ref _resetProcessor, 1);

        var hotkeysChanged = previous is null ||
                             previous.ActivateHotkey != compiled.ActivateHotkey ||
                             previous.DeactivateHotkey != compiled.DeactivateHotkey;

        if (hotkeysChanged && Volatile.Read(ref _running) == 1 && _hookThreadId != 0)
        {
            NativeMethods.PostThreadMessage(_hookThreadId, NativeMethods.WM_RELOAD_HOTKEYS, IntPtr.Zero, IntPtr.Zero);
        }
    }

    public void SetEmulationActive(bool active)
    {
        ResetInputState();
        Interlocked.Exchange(ref _emulationActive, active ? 1 : 0);
        Interlocked.Exchange(ref _resetProcessor, 1);
        if (!active) SetMouseSpeed(0);
    }

    private void ResetInputState()
    {
        lock (_inputStateGate)
        {
            _downKeys.Clear();
            _downMouseControls.Clear();
        }

        _suppressedKeys.Clear();
        _suppressedMouse.Clear();
        _hotkeyDownKeys.Clear();
    }

    public void SetTextInputMode(bool enabled)
    {
        Interlocked.Exchange(ref _textInputMode, enabled ? 1 : 0);
        Interlocked.Exchange(ref _resetProcessor, 1);
    }

    public void CaptureNextKeyboardKey(Action<KeyboardCaptureResult> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        Action<KeyboardCaptureResult>? previous;
        lock (_captureGate)
        {
            previous = _keyboardCapture;
            _keyboardCapture = callback;
            _mouseCapture = null;
            _hotkeyCapture = null;
            _captureMode = CaptureMode.Keyboard;
        }
        previous?.Invoke(KeyboardCaptureResult.Cancel());
    }

    public void CaptureNextMouseControl(Action<MouseCaptureResult> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        Action<MouseCaptureResult>? previous;
        lock (_captureGate)
        {
            previous = _mouseCapture;
            _mouseCapture = callback;
            _keyboardCapture = null;
            _hotkeyCapture = null;
            _captureMode = CaptureMode.Mouse;
        }
        previous?.Invoke(MouseCaptureResult.Cancel());
    }

    public void CaptureNextHotkey(Action<HotkeyCaptureResult> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        Action<HotkeyCaptureResult>? previous;
        lock (_captureGate)
        {
            previous = _hotkeyCapture;
            _hotkeyCapture = callback;
            _keyboardCapture = null;
            _mouseCapture = null;
            _captureMode = CaptureMode.Hotkey;
        }
        previous?.Invoke(HotkeyCaptureResult.Cancel());
    }

    public void CancelCapture() => CancelCaptureCore(invokeCallbacks: true);

    public void ResetCalibrationPeak() => Interlocked.Exchange(ref _calibrationPeakBits, 0);

    public double GetCalibrationPeakSpeed() => BitConverter.Int64BitsToDouble(Interlocked.Read(ref _calibrationPeakBits));

    private void HookThreadMain()
    {
        _hookThreadId = NativeMethods.GetCurrentThreadId();
        var module = NativeMethods.GetModuleHandle(null);

        try
        {
            _keyboardProc = KeyboardProc;
            _keyboardHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _keyboardProc, module, 0);
            if (_keyboardHook == IntPtr.Zero)
            {
                RaiseFault($"Não foi possível instalar o gancho de teclado (erro {Marshal.GetLastWin32Error()}).");
            }
            else
            {
                Volatile.Write(ref _keyboardOperational, 1);
            }

            _mouseProc = MouseProc;
            _mouseHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _mouseProc, module, 0);
            if (_mouseHook == IntPtr.Zero)
            {
                RaiseFault($"Não foi possível instalar o gancho de mouse (erro {Marshal.GetLastWin32Error()}).");
            }
            else
            {
                Volatile.Write(ref _mouseOperational, 1);
            }

            try
            {
                _rawInputWindow = new RawInputWindow(OnRawMouseDelta);
                if (_rawInputWindow.IsRegistered)
                {
                    Volatile.Write(ref _rawMouseOperational, 1);
                }
                else
                {
                    _logger.Warn($"Raw Input indisponível (erro {_rawInputWindow.RegistrationError}); usando movimento do gancho como fallback.");
                }
            }
            catch (Exception ex)
            {
                _logger.Warn($"Falha ao criar a janela de Raw Input: {ex.Message}");
            }

            RegisterHotkeys();
        }
        finally
        {
            _hookReady.Set();
        }

        if (Volatile.Read(ref _running) == 0)
        {
            CleanupHooks();
            return;
        }

        try
        {
            while (true)
            {
                var result = NativeMethods.GetMessage(out var message, IntPtr.Zero, 0, 0);
                if (result <= 0) break;

                if (message.message == NativeMethods.WM_HOTKEY)
                {
                    if (!IsCaptureActive() && Volatile.Read(ref _textInputMode) == 0)
                    {
                        var action = message.wParam.ToInt32() == 1 ? HotkeyAction.Activate : HotkeyAction.Deactivate;
                        RaiseHotkey(action);
                    }
                    continue;
                }

                if (message.message == NativeMethods.WM_RELOAD_HOTKEYS)
                {
                    RegisterHotkeys();
                    continue;
                }

                NativeMethods.TranslateMessage(ref message);
                NativeMethods.DispatchMessage(ref message);
            }
        }
        catch (Exception ex)
        {
            RaiseFault($"O laço de mensagens de entrada falhou: {ex.Message}");
        }
        finally
        {
            CleanupHooks();
        }
    }

    private void CleanupHooks()
    {
        try { UnregisterHotkeys(); } catch { }
        if (_keyboardHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = IntPtr.Zero;
        }
        if (_mouseHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }
        try { _rawInputWindow?.Dispose(); } catch { }
        _rawInputWindow = null;
        Volatile.Write(ref _keyboardOperational, 0);
        Volatile.Write(ref _mouseOperational, 0);
        Volatile.Write(ref _rawMouseOperational, 0);
        _suppressedKeys.Clear();
        _suppressedMouse.Clear();
        _hotkeyDownKeys.Clear();
    }

    private void RegisterHotkeys()
    {
        UnregisterHotkeys();
        var config = Volatile.Read(ref _config);
        if (config is null) return;

        RegisterOneHotkey(1, config.ActivateHotkey, "ativação");
        RegisterOneHotkey(2, config.DeactivateHotkey, "desativação");
    }

    private void RegisterOneHotkey(int id, HotkeyBinding binding, string label)
    {
        if (binding.VirtualKey == 0) return;
        var ok = NativeMethods.RegisterHotKey(
            IntPtr.Zero,
            id,
            (uint)binding.Modifiers | NativeMethods.MOD_NOREPEAT,
            (uint)binding.VirtualKey);

        if (!ok)
        {
            _logger.Warn($"Não foi possível registrar o atalho global de {label} (erro {Marshal.GetLastWin32Error()}). O gancho de baixo nível continuará tratando o atalho.");
        }
    }

    private void UnregisterHotkeys()
    {
        NativeMethods.UnregisterHotKey(IntPtr.Zero, 1);
        NativeMethods.UnregisterHotKey(IntPtr.Zero, 2);
    }

    private IntPtr KeyboardProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0) return NativeMethods.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);

        try
        {
            var message = wParam.ToInt32();
            var isDown = message is NativeMethods.WM_KEYDOWN or NativeMethods.WM_SYSKEYDOWN;
            var isUp = message is NativeMethods.WM_KEYUP or NativeMethods.WM_SYSKEYUP;
            if (!isDown && !isUp) return NativeMethods.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);

            var data = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
            var virtualKey = (int)data.vkCode;

            if (isDown)
            {
                if (TryHandleKeyboardCapture(virtualKey))
                {
                    _suppressedKeys.Add(virtualKey);
                    return (IntPtr)1;
                }

                if (TryHandleHotkeyCapture(virtualKey))
                {
                    _suppressedKeys.Add(virtualKey);
                    return (IntPtr)1;
                }

                if (Volatile.Read(ref _textInputMode) == 0)
                {
                    if (TryMatchHotkey(virtualKey, out var hotkeyAction))
                    {
                        var firstPress = _hotkeyDownKeys.Add(virtualKey);
                        _suppressedKeys.Add(virtualKey);
                        if (firstPress) RaiseHotkey(hotkeyAction);
                        return (IntPtr)1;
                    }

                    if (Volatile.Read(ref _emulationActive) == 1)
                    {
                        // While the virtual controller is active the physical
                        // keyboard is fully captured: every key is consumed and
                        // only the configured hotkeys (handled above) still act
                        // on Windows. This prevents games and apps from seeing
                        // the keys that are driving the controller.
                        lock (_inputStateGate) _downKeys.Add(virtualKey);
                        _suppressedKeys.Add(virtualKey);
                        return (IntPtr)1;
                    }
                }

                return NativeMethods.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
            }

            var wasSuppressed = _suppressedKeys.Remove(virtualKey);
            _hotkeyDownKeys.Remove(virtualKey);
            lock (_inputStateGate) _downKeys.Remove(virtualKey);
            return wasSuppressed
                ? (IntPtr)1
                : NativeMethods.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
        }
        catch
        {
            return NativeMethods.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
        }
    }

    private IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0) return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);

        try
        {
            var message = wParam.ToInt32();
            var data = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);

            if (message == NativeMethods.WM_MOUSEMOVE)
            {
                if (Volatile.Read(ref _rawInputSeen) == 0)
                {
                    if (Interlocked.Exchange(ref _hasHookPoint, 1) == 1)
                    {
                        AddMouseDelta(data.pt.X - _lastHookX, data.pt.Y - _lastHookY);
                    }
                    _lastHookX = data.pt.X;
                    _lastHookY = data.pt.Y;
                }

                // While emulation is active the physical cursor must stay still:
                // mouse movement is converted into the right stick and the
                // pointer is no longer allowed to travel across the desktop.
                if (Volatile.Read(ref _textInputMode) == 0 &&
                    Volatile.Read(ref _emulationActive) == 1)
                {
                    return (IntPtr)1;
                }

                return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
            }

            if (message == NativeMethods.WM_MOUSEWHEEL)
            {
                var delta = (short)((data.mouseData >> 16) & 0xFFFF);
                var control = delta >= 0 ? MouseControl.WheelUp : MouseControl.WheelDown;

                if (TryHandleMouseCapture(control)) return (IntPtr)1;

                var config = Volatile.Read(ref _config);
                var mapped = config is not null && config.MappedMouseControls.Contains(control);
                if (mapped) SetWheelPulse(control);

                if (Volatile.Read(ref _textInputMode) == 0 &&
                    Volatile.Read(ref _emulationActive) == 1)
                {
                    return (IntPtr)1;
                }

                return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
            }

            var mouseControl = message switch
            {
                NativeMethods.WM_LBUTTONDOWN or NativeMethods.WM_LBUTTONUP => MouseControl.LeftButton,
                NativeMethods.WM_RBUTTONDOWN or NativeMethods.WM_RBUTTONUP => MouseControl.RightButton,
                NativeMethods.WM_MBUTTONDOWN or NativeMethods.WM_MBUTTONUP => MouseControl.MiddleButton,
                NativeMethods.WM_XBUTTONDOWN or NativeMethods.WM_XBUTTONUP =>
                    ((data.mouseData >> 16) & 0xFFFF) == 1 ? MouseControl.XButton1 : MouseControl.XButton2,
                _ => (MouseControl?)null
            };

            if (mouseControl is null) return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);

            var isDown = message is NativeMethods.WM_LBUTTONDOWN or NativeMethods.WM_RBUTTONDOWN
                or NativeMethods.WM_MBUTTONDOWN or NativeMethods.WM_XBUTTONDOWN;
            var isUp = message is NativeMethods.WM_LBUTTONUP or NativeMethods.WM_RBUTTONUP
                or NativeMethods.WM_MBUTTONUP or NativeMethods.WM_XBUTTONUP;

            if (isDown)
            {
                if (TryHandleMouseCapture(mouseControl.Value))
                {
                    _suppressedMouse.Add(mouseControl.Value);
                    return (IntPtr)1;
                }

                if (Volatile.Read(ref _textInputMode) == 0 &&
                    Volatile.Read(ref _emulationActive) == 1)
                {
                    // Every mouse button is captured while the controller is
                    // active, whether it is mapped or not. The physical state
                    // is tracked here because suppressed input never reaches
                    // GetAsyncKeyState.
                    lock (_inputStateGate) _downMouseControls.Add(mouseControl.Value);
                    _suppressedMouse.Add(mouseControl.Value);
                    return (IntPtr)1;
                }

                return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
            }

            if (isUp)
            {
                lock (_inputStateGate) _downMouseControls.Remove(mouseControl.Value);
                if (_suppressedMouse.Remove(mouseControl.Value))
                    return (IntPtr)1;
            }

            return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }
        catch
        {
            return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }
    }

    private bool TryMatchHotkey(int virtualKey, out HotkeyAction action)
    {
        action = HotkeyAction.Activate;
        var config = Volatile.Read(ref _config);
        if (config is null) return false;

        var modifiers = GetCurrentModifiers();

        if (config.ActivateHotkey.VirtualKey == virtualKey && config.ActivateHotkey.Modifiers == modifiers)
        {
            action = HotkeyAction.Activate;
            return true;
        }

        if (config.DeactivateHotkey.VirtualKey == virtualKey && config.DeactivateHotkey.Modifiers == modifiers)
        {
            action = HotkeyAction.Deactivate;
            return true;
        }

        return false;
    }

    private HotkeyModifiers GetCurrentModifiers()
    {
        var modifiers = HotkeyModifiers.None;
        if (IsTrackedKeyDown(NativeMethods.VK_CONTROL) || IsTrackedKeyDown(NativeMethods.VK_LCONTROL) || IsTrackedKeyDown(NativeMethods.VK_RCONTROL))
            modifiers |= HotkeyModifiers.Control;
        if (IsTrackedKeyDown(NativeMethods.VK_MENU) || IsTrackedKeyDown(NativeMethods.VK_LMENU) || IsTrackedKeyDown(NativeMethods.VK_RMENU))
            modifiers |= HotkeyModifiers.Alt;
        if (IsTrackedKeyDown(NativeMethods.VK_SHIFT) || IsTrackedKeyDown(NativeMethods.VK_LSHIFT) || IsTrackedKeyDown(NativeMethods.VK_RSHIFT))
            modifiers |= HotkeyModifiers.Shift;
        if (IsTrackedKeyDown(NativeMethods.VK_LWIN) || IsTrackedKeyDown(NativeMethods.VK_RWIN))
            modifiers |= HotkeyModifiers.Win;
        return modifiers;
    }

    private void RaiseHotkey(HotkeyAction action)
    {
        var now = Stopwatch.GetTimestamp();
        var debounceTicks = Stopwatch.Frequency * HotkeyDebounceMs / 1000;
        if (action == HotkeyAction.Activate)
        {
            if (now - _lastActivate < debounceTicks) return;
            _lastActivate = now;
        }
        else
        {
            if (now - _lastDeactivate < debounceTicks) return;
            _lastDeactivate = now;
        }

        try { HotkeyPressed?.Invoke(action); }
        catch (Exception ex) { _logger.Error("Falha no tratador do atalho global.", ex); }
    }

    private void FrameLoop()
    {
        NativeMethods.timeBeginPeriod(1);
        var stopwatch = Stopwatch.StartNew();
        var intervalTicks = Stopwatch.Frequency * FrameIntervalMs / 1000;
        var nextFrame = Stopwatch.GetTimestamp();
        var lastFrame = nextFrame;
        var previousTextMode = 0;

        try
        {
            while (Volatile.Read(ref _running) == 1)
            {
                var start = Stopwatch.GetTimestamp();
                var config = Volatile.Read(ref _config);
                if (config is not null)
                {
                    if (Interlocked.Exchange(ref _resetProcessor, 0) == 1)
                        _mouseProcessor.Reset();

                    var textMode = Volatile.Read(ref _textInputMode);
                    if (textMode != previousTextMode)
                    {
                        _mouseProcessor.Reset();
                        previousTextMode = textMode;
                    }

                    var deltaSeconds = Stopwatch.GetElapsedTime(lastFrame, start).TotalSeconds;
                    lastFrame = start;

                    var frame = BuildFrame(config, deltaSeconds, textMode == 1);
                    Interlocked.Exchange(ref _currentFrame, new FrameSnapshot(frame));

                    if (Volatile.Read(ref _emulationActive) == 1)
                    {
                        try { FrameReady?.Invoke(frame); }
                        catch (Exception ex) { _logger.Error("Falha ao entregar um frame ao emulador.", ex); }
                    }
                }

                nextFrame += intervalTicks;
                var remaining = nextFrame - Stopwatch.GetTimestamp();
                if (remaining > 0)
                {
                    var milliseconds = Math.Max(0.5, remaining * 1000.0 / Stopwatch.Frequency);
                    _frameStop.Wait(TimeSpan.FromMilliseconds(milliseconds));
                }
                else
                {
                    nextFrame = Stopwatch.GetTimestamp();
                }
            }
        }
        catch (Exception ex)
        {
            RaiseFault($"O gerador de frames foi interrompido: {ex.Message}");
        }
        finally
        {
            NativeMethods.timeEndPeriod(1);
        }
    }

    private ControllerFrame BuildFrame(CompiledInputConfiguration config, double deltaSeconds, bool textMode)
    {
        var dx = Interlocked.Exchange(ref _mouseDx, 0);
        var dy = Interlocked.Exchange(ref _mouseDy, 0);

        if (textMode || IsCaptureActive())
        {
            _mouseProcessor.Reset();
            SetMouseSpeed(0);
            return ControllerFrame.Neutral;
        }

        var (rightX, rightY) = _mouseProcessor.Update(dx, dy, deltaSeconds, config.Mouse);
        var speed = _mouseProcessor.LastRawSpeed;
        SetMouseSpeed(speed);
        if (speed > 0) UpdateCalibrationPeak(speed);

        var buttons = ControllerButtons.None;
        if (IsActionActive(config, ControllerAction.Cross)) buttons |= ControllerButtons.Cross;
        if (IsActionActive(config, ControllerAction.Circle)) buttons |= ControllerButtons.Circle;
        if (IsActionActive(config, ControllerAction.Square)) buttons |= ControllerButtons.Square;
        if (IsActionActive(config, ControllerAction.Triangle)) buttons |= ControllerButtons.Triangle;
        if (IsActionActive(config, ControllerAction.L1)) buttons |= ControllerButtons.L1;
        if (IsActionActive(config, ControllerAction.R1)) buttons |= ControllerButtons.R1;
        if (IsActionActive(config, ControllerAction.L3)) buttons |= ControllerButtons.L3;
        if (IsActionActive(config, ControllerAction.R3)) buttons |= ControllerButtons.R3;
        if (IsActionActive(config, ControllerAction.Options)) buttons |= ControllerButtons.Options;
        if (IsActionActive(config, ControllerAction.Share)) buttons |= ControllerButtons.Share;
        if (IsActionActive(config, ControllerAction.PS)) buttons |= ControllerButtons.PS;
        if (IsActionActive(config, ControllerAction.Touchpad)) buttons |= ControllerButtons.Touchpad;

        var dpad = StickMath.ToDPad(
            IsActionActive(config, ControllerAction.DPadUp),
            IsActionActive(config, ControllerAction.DPadDown),
            IsActionActive(config, ControllerAction.DPadLeft),
            IsActionActive(config, ControllerAction.DPadRight));

        var (leftX, leftY) = StickMath.FromDigital(
            IsKeyboardActionActive(config, ControllerAction.LeftStickUp),
            IsKeyboardActionActive(config, ControllerAction.LeftStickDown),
            IsKeyboardActionActive(config, ControllerAction.LeftStickLeft),
            IsKeyboardActionActive(config, ControllerAction.LeftStickRight));

        return new ControllerFrame(
            buttons,
            StickMath.ToByte(leftX),
            StickMath.ToByte(leftY),
            StickMath.ToByte(rightX),
            StickMath.ToByte(rightY),
            IsActionActive(config, ControllerAction.L2) ? (byte)255 : (byte)0,
            IsActionActive(config, ControllerAction.R2) ? (byte)255 : (byte)0,
            dpad);
    }

    private bool IsKeyboardActionActive(CompiledInputConfiguration config, ControllerAction action)
    {
        return config.KeyboardBindings.TryGetValue(action, out var key) && key is > 0 && IsTrackedKeyDown(key.Value);
    }

    private bool IsTrackedKeyDown(int virtualKey)
    {
        if (virtualKey <= 0) return false;
        lock (_inputStateGate)
        {
            if (_downKeys.Contains(virtualKey)) return true;
        }

        // Fallback for keys that were already held before activation (their
        // key-down was not suppressed, so the OS state is still valid).
        return IsKeyDown(virtualKey);
    }

    private bool IsActionActive(CompiledInputConfiguration config, ControllerAction action)
    {
        if (IsKeyboardActionActive(config, action)) return true;

        if (!config.MouseControlsByAction.TryGetValue(action, out var controls)) return false;
        foreach (var control in controls)
        {
            if (IsMouseControlActive(control)) return true;
        }

        return false;
    }

    private bool IsMouseControlActive(MouseControl control)
    {
        if (control == MouseControl.WheelUp || control == MouseControl.WheelDown)
            return IsWheelPulseActive(control);

        var virtualKey = control switch
        {
            MouseControl.LeftButton => NativeMethods.VK_LBUTTON,
            MouseControl.RightButton => NativeMethods.VK_RBUTTON,
            MouseControl.MiddleButton => NativeMethods.VK_MBUTTON,
            MouseControl.XButton1 => NativeMethods.VK_XBUTTON1,
            MouseControl.XButton2 => NativeMethods.VK_XBUTTON2,
            _ => 0
        };

        if (virtualKey == 0) return false;

        lock (_inputStateGate)
        {
            if (_downMouseControls.Contains(control)) return true;
        }

        return IsKeyDown(virtualKey);
    }

    private bool IsWheelPulseActive(MouseControl control)
    {
        var index = (int)control;
        if (index < 0 || index >= _wheelPulseUntil.Length) return false;
        return Interlocked.Read(ref _wheelPulseUntil[index]) > Stopwatch.GetTimestamp();
    }

    private void SetWheelPulse(MouseControl control)
    {
        var index = (int)control;
        if (index < 0 || index >= _wheelPulseUntil.Length) return;
        var until = Stopwatch.GetTimestamp() + Stopwatch.Frequency * WheelPulseMs / 1000;
        Interlocked.Exchange(ref _wheelPulseUntil[index], until);
    }

    private static bool IsKeyDown(int virtualKey)
    {
        if (virtualKey <= 0) return false;
        return (NativeMethods.GetAsyncKeyState(virtualKey) & 0x8000) != 0;
    }

    private void OnRawMouseDelta(int dx, int dy)
    {
        Interlocked.Exchange(ref _rawInputSeen, 1);
        AddMouseDelta(dx, dy);
    }

    private void AddMouseDelta(int dx, int dy)
    {
        if (dx == 0 && dy == 0) return;
        dx = Math.Clamp(dx, -4000, 4000);
        dy = Math.Clamp(dy, -4000, 4000);
        Interlocked.Add(ref _mouseDx, dx);
        Interlocked.Add(ref _mouseDy, dy);
    }

    private void SetMouseSpeed(double speed)
    {
        Interlocked.Exchange(ref _mouseSpeedBits, BitConverter.DoubleToInt64Bits(speed));
    }

    private void UpdateCalibrationPeak(double speed)
    {
        var bits = Interlocked.Read(ref _calibrationPeakBits);
        while (true)
        {
            var current = BitConverter.Int64BitsToDouble(bits);
            if (speed <= current) return;
            var previous = Interlocked.CompareExchange(ref _calibrationPeakBits, BitConverter.DoubleToInt64Bits(speed), bits);
            if (previous == bits) return;
            bits = previous;
        }
    }

    private bool IsCaptureActive()
    {
        lock (_captureGate)
        {
            return _captureMode != CaptureMode.None;
        }
    }

    private bool TryHandleKeyboardCapture(int virtualKey)
    {
        Action<KeyboardCaptureResult>? callback = null;
        lock (_captureGate)
        {
            if (_captureMode == CaptureMode.Keyboard)
            {
                callback = _keyboardCapture;
                _captureMode = CaptureMode.None;
                _keyboardCapture = null;
            }
        }

        if (callback is null) return false;
        callback(virtualKey == NativeMethods.VK_ESCAPE
            ? KeyboardCaptureResult.Cancel()
            : new KeyboardCaptureResult(virtualKey, false));
        return true;
    }

    private bool TryHandleMouseCapture(MouseControl control)
    {
        Action<MouseCaptureResult>? callback = null;
        lock (_captureGate)
        {
            if (_captureMode == CaptureMode.Mouse)
            {
                callback = _mouseCapture;
                _captureMode = CaptureMode.None;
                _mouseCapture = null;
            }
        }

        if (callback is null) return false;
        callback(new MouseCaptureResult(control, false));
        return true;
    }

    private bool TryHandleHotkeyCapture(int virtualKey)
    {
        Action<HotkeyCaptureResult>? callback = null;
        HotkeyCaptureResult? result = null;

        lock (_captureGate)
        {
            if (_captureMode != CaptureMode.Hotkey) return false;

            var modifiers = GetCurrentModifiers();
            if (virtualKey == NativeMethods.VK_ESCAPE && modifiers == HotkeyModifiers.None)
            {
                callback = _hotkeyCapture;
                _captureMode = CaptureMode.None;
                _hotkeyCapture = null;
                result = HotkeyCaptureResult.Cancel();
            }
            else if (!IsModifierKey(virtualKey))
            {
                callback = _hotkeyCapture;
                _captureMode = CaptureMode.None;
                _hotkeyCapture = null;
                result = new HotkeyCaptureResult(new HotkeyBinding(modifiers, virtualKey), false);
            }
            else
            {
                // Modifier alone: keep waiting for the actual key, but suppress the modifier event.
                return true;
            }
        }

        callback?.Invoke(result ?? HotkeyCaptureResult.Cancel());
        return true;
    }

    private static bool IsModifierKey(int virtualKey) => virtualKey is
        NativeMethods.VK_SHIFT or NativeMethods.VK_CONTROL or NativeMethods.VK_MENU or
        NativeMethods.VK_LWIN or NativeMethods.VK_RWIN or
        NativeMethods.VK_LSHIFT or NativeMethods.VK_RSHIFT or
        NativeMethods.VK_LCONTROL or NativeMethods.VK_RCONTROL or
        NativeMethods.VK_LMENU or NativeMethods.VK_RMENU;

    private void CancelCaptureCore(bool invokeCallbacks)
    {
        Action<KeyboardCaptureResult>? keyboard = null;
        Action<MouseCaptureResult>? mouse = null;
        Action<HotkeyCaptureResult>? hotkey = null;

        lock (_captureGate)
        {
            if (_captureMode == CaptureMode.None) return;
            keyboard = _keyboardCapture;
            mouse = _mouseCapture;
            hotkey = _hotkeyCapture;
            _keyboardCapture = null;
            _mouseCapture = null;
            _hotkeyCapture = null;
            _captureMode = CaptureMode.None;
        }

        if (!invokeCallbacks) return;
        keyboard?.Invoke(KeyboardCaptureResult.Cancel());
        mouse?.Invoke(MouseCaptureResult.Cancel());
        hotkey?.Invoke(HotkeyCaptureResult.Cancel());
    }

    private void RaiseFault(string message)
    {
        _logger.Error(message);
        try { Fault?.Invoke(message); }
        catch { }
    }

    private sealed class FrameSnapshot
    {
        public FrameSnapshot(ControllerFrame frame) => Frame = frame;
        public ControllerFrame Frame { get; }
    }

    private enum CaptureMode
    {
        None,
        Keyboard,
        Mouse,
        Hotkey
    }

}



