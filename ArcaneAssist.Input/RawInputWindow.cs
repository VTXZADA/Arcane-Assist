using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace ArcaneAssist.Input;

/// <summary>Hidden window that receives raw mouse deltas, unaffected by pointer acceleration.</summary>
internal sealed class RawInputWindow : IDisposable
{
    private static readonly object ClassGate = new();
    private static bool _classRegistered;
    private static readonly string ClassName = "ArcaneAssist.RawInput." + Environment.ProcessId;
    private static readonly NativeMethods.WndProcDelegate StaticWndProc = WndProc;
    private static readonly ConcurrentDictionary<IntPtr, RawInputWindow> Windows = new();

    private IntPtr _handle;
    private bool _hasAbsolutePosition;
    private int _lastAbsoluteX;
    private int _lastAbsoluteY;

    public RawInputWindow(Action<int, int> onMouseDelta)
    {
        MouseDelta = onMouseDelta;
        EnsureClass();

        var hInstance = NativeMethods.GetModuleHandle(null);
        _handle = NativeMethods.CreateWindowEx(
            0,
            ClassName,
            "Arcane Assist Raw Input",
            NativeMethods.WS_POPUP,
            0, 0, 0, 0,
            IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);

        if (_handle == IntPtr.Zero)
        {
            RegistrationError = Marshal.GetLastWin32Error();
            return;
        }

        Windows[_handle] = this;
        var device = new NativeMethods.RAWINPUTDEVICE
        {
            usUsagePage = 0x01,
            usUsage = 0x02,
            dwFlags = NativeMethods.RIDEV_INPUTSINK,
            hwndTarget = _handle
        };

        if (!NativeMethods.RegisterRawInputDevices(new[] { device }, 1, (uint)Marshal.SizeOf<NativeMethods.RAWINPUTDEVICE>()))
        {
            RegistrationError = Marshal.GetLastWin32Error();
        }
        else
        {
            IsRegistered = true;
        }
    }

    public Action<int, int> MouseDelta { get; }
    public bool IsRegistered { get; private set; }
    public int RegistrationError { get; private set; }

    private static void EnsureClass()
    {
        lock (ClassGate)
        {
            if (_classRegistered) return;
            var wc = new NativeMethods.WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.WNDCLASSEX>(),
                style = 0,
                lpfnWndProc = StaticWndProc,
                hInstance = NativeMethods.GetModuleHandle(null),
                lpszClassName = ClassName
            };

            var atom = NativeMethods.RegisterClassEx(ref wc);
            if (atom == 0)
            {
                var error = Marshal.GetLastWin32Error();
                if (error != 1410) // ERROR_CLASS_ALREADY_EXISTS
                    throw new InvalidOperationException($"Não foi possível registrar a janela de entrada bruta (erro {error}).");
            }

            _classRegistered = true;
        }
    }

    private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == NativeMethods.WM_INPUT && Windows.TryGetValue(hWnd, out var window))
        {
            window.HandleRawInput(lParam);
            return IntPtr.Zero;
        }

        return NativeMethods.DefWindowProc(hWnd, msg, wParam, lParam);
    }

    private void HandleRawInput(IntPtr rawInputHandle)
    {
        try
        {
            var headerSize = (uint)Marshal.SizeOf<NativeMethods.RAWINPUTHEADER>();
            var size = 0u;
            var first = NativeMethods.GetRawInputData(rawInputHandle, NativeMethods.RID_INPUT, IntPtr.Zero, ref size, headerSize);
            if (first == uint.MaxValue || size == 0) return;

            var buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                var read = NativeMethods.GetRawInputData(rawInputHandle, NativeMethods.RID_INPUT, buffer, ref size, headerSize);
                if (read == uint.MaxValue) return;

                var header = Marshal.PtrToStructure<NativeMethods.RAWINPUTHEADER>(buffer);
                if (header.dwType != NativeMethods.RIM_TYPEMOUSE) return;

                var mouse = Marshal.PtrToStructure<NativeMethods.RAWMOUSE>(
                    IntPtr.Add(buffer, Marshal.SizeOf<NativeMethods.RAWINPUTHEADER>()));

                const ushort mouseMoveAbsolute = 0x0001;
                if ((mouse.usFlags & mouseMoveAbsolute) != 0)
                {
                    if (!_hasAbsolutePosition)
                    {
                        _hasAbsolutePosition = true;
                        _lastAbsoluteX = mouse.lLastX;
                        _lastAbsoluteY = mouse.lLastY;
                        return;
                    }

                    var dx = mouse.lLastX - _lastAbsoluteX;
                    var dy = mouse.lLastY - _lastAbsoluteY;
                    _lastAbsoluteX = mouse.lLastX;
                    _lastAbsoluteY = mouse.lLastY;
                    if (dx != 0 || dy != 0) MouseDelta(Clamp(dx), Clamp(dy));
                }
                else
                {
                    if (mouse.lLastX != 0 || mouse.lLastY != 0)
                        MouseDelta(Clamp(mouse.lLastX), Clamp(mouse.lLastY));
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch
        {
            // A malformed raw-input packet must never take down the message loop.
        }
    }

    private static int Clamp(int value) => Math.Clamp(value, -4000, 4000);

    public void Dispose()
    {
        if (_handle == IntPtr.Zero) return;
        Windows.TryRemove(_handle, out _);
        NativeMethods.DestroyWindow(_handle);
        _handle = IntPtr.Zero;
        IsRegistered = false;
    }
}
