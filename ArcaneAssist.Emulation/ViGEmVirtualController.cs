using System.Diagnostics;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Exceptions;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.DualShock4;
using Nefarius.ViGEm.Client.Targets.Xbox360;
using ArcaneAssist.Core.Emulation;
using ArcaneAssist.Core.Models;
using ArcaneAssist.Core.Services;

namespace ArcaneAssist.Emulation;

public sealed class ViGEmControllerFactory : IVirtualControllerFactory
{
    private readonly IAppLogger _logger;

    public ViGEmControllerFactory(IAppLogger logger)
    {
        _logger = logger;
    }

    public DriverProbeResult Probe()
    {
        try
        {
            using var client = new ViGEmClient();
            var version = TryGetDriverVersion();
            return new DriverProbeResult(true, "Driver ViGEmBus instalado e acessível.", version);
        }
        catch (VigemBusNotFoundException)
        {
            return DriverProbeResult.Unavailable(
                "O driver ViGEmBus não está instalado. Instale o componente oficial de emulação para criar o controle virtual.");
        }
        catch (VigemBusVersionMismatchException ex)
        {
            return DriverProbeResult.Unavailable(
                $"A versão do driver ViGEmBus é incompatível com o Arcane Assist. Detalhe: {ex.Message}");
        }
        catch (Exception ex)
        {
            _logger.Error("Falha ao verificar o driver ViGEmBus.", ex);
            return DriverProbeResult.Unavailable($"Não foi possível acessar o driver ViGEmBus: {ex.Message}");
        }
    }

    public IVirtualController Create(VirtualControllerType type)
    {
        var client = new ViGEmClient();
        try
        {
            return type switch
            {
                VirtualControllerType.Xbox360 =>
                    new Xbox360VirtualController(client, client.CreateXbox360Controller()),
                _ => new DualShock4VirtualController(client, client.CreateDualShock4Controller())
            };
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static string? TryGetDriverVersion()
    {
        try
        {
            var path = Path.Combine(Environment.SystemDirectory, "drivers", "ViGEmBus.sys");
            if (!File.Exists(path)) return null;
            var info = FileVersionInfo.GetVersionInfo(path);
            return string.IsNullOrWhiteSpace(info.FileVersion) ? null : info.FileVersion;
        }
        catch
        {
            return null;
        }
    }
}

internal abstract class ViGEmVirtualControllerBase : IVirtualController
{
    private readonly ViGEmClient _client;
    private readonly IVirtualGamepad _controller;
    private readonly object _gate = new();
    private bool _disposed;

    protected ViGEmVirtualControllerBase(ViGEmClient client, IVirtualGamepad controller)
    {
        _client = client;
        _controller = controller;
        _controller.AutoSubmitReport = false;
    }

    public abstract string DisplayName { get; }
    public bool IsConnected { get; private set; }

    public void Connect()
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            if (IsConnected) return;
            _controller.AutoSubmitReport = false;
            _controller.Connect();
            IsConnected = true;
            Apply(ControllerFrame.Neutral);
            _controller.SubmitReport();
        }
    }

    public void Submit(ControllerFrame frame)
    {
        lock (_gate)
        {
            if (_disposed || !IsConnected) return;
            Apply(frame);
            _controller.SubmitReport();
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            if (_disposed || !IsConnected) return;
            _controller.ResetReport();
            Apply(ControllerFrame.Neutral);
            _controller.SubmitReport();
        }
    }

    public void Disconnect()
    {
        lock (_gate)
        {
            if (!IsConnected) return;
            IsConnected = false;
            try { _controller.Disconnect(); }
            catch { }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            try { _controller.Disconnect(); } catch { }
            IsConnected = false;
        }

        try { _client.Dispose(); } catch { }
    }

    protected abstract void Apply(ControllerFrame frame);

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(GetType().Name);
    }
}

internal sealed class DualShock4VirtualController : ViGEmVirtualControllerBase
{
    private static readonly (ControllerButtons Flag, DualShock4Button Button)[] ButtonMap =
    {
        (ControllerButtons.Cross, DualShock4Button.Cross),
        (ControllerButtons.Circle, DualShock4Button.Circle),
        (ControllerButtons.Square, DualShock4Button.Square),
        (ControllerButtons.Triangle, DualShock4Button.Triangle),
        (ControllerButtons.L1, DualShock4Button.ShoulderLeft),
        (ControllerButtons.R1, DualShock4Button.ShoulderRight),
        (ControllerButtons.L3, DualShock4Button.ThumbLeft),
        (ControllerButtons.R3, DualShock4Button.ThumbRight),
        (ControllerButtons.Options, DualShock4Button.Options),
        (ControllerButtons.Share, DualShock4Button.Share)
    };

    private readonly IDualShock4Controller _controller;

    public DualShock4VirtualController(ViGEmClient client, IDualShock4Controller controller)
        : base(client, controller)
    {
        _controller = controller;
    }

    public override string DisplayName => "PlayStation DualShock 4 (ViGEmBus)";

    protected override void Apply(ControllerFrame frame)
    {
        foreach (var (flag, button) in ButtonMap)
            _controller.SetButtonState(button, frame.Has(flag));

        _controller.SetButtonState(DualShock4Button.TriggerLeft, frame.LeftTrigger > 0);
        _controller.SetButtonState(DualShock4Button.TriggerRight, frame.RightTrigger > 0);

        _controller.SetAxisValue(DualShock4Axis.LeftThumbX, frame.LeftX);
        _controller.SetAxisValue(DualShock4Axis.LeftThumbY, frame.LeftY);
        _controller.SetAxisValue(DualShock4Axis.RightThumbX, frame.RightX);
        _controller.SetAxisValue(DualShock4Axis.RightThumbY, frame.RightY);
        _controller.SetSliderValue(DualShock4Slider.LeftTrigger, frame.LeftTrigger);
        _controller.SetSliderValue(DualShock4Slider.RightTrigger, frame.RightTrigger);

        _controller.SetDPadDirection(frame.DPad switch
        {
            DPadDirection.North => DualShock4DPadDirection.North,
            DPadDirection.NorthEast => DualShock4DPadDirection.Northeast,
            DPadDirection.East => DualShock4DPadDirection.East,
            DPadDirection.SouthEast => DualShock4DPadDirection.Southeast,
            DPadDirection.South => DualShock4DPadDirection.South,
            DPadDirection.SouthWest => DualShock4DPadDirection.Southwest,
            DPadDirection.West => DualShock4DPadDirection.West,
            DPadDirection.NorthWest => DualShock4DPadDirection.Northwest,
            _ => DualShock4DPadDirection.None
        });

        byte special = 0;
        if (frame.Has(ControllerButtons.PS)) special |= (byte)DualShock4SpecialButton.Ps.Value;
        if (frame.Has(ControllerButtons.Touchpad)) special |= (byte)DualShock4SpecialButton.Touchpad.Value;
        _controller.SetSpecialButtonsFull(special);
    }
}

internal sealed class Xbox360VirtualController : ViGEmVirtualControllerBase
{
    private static readonly (ControllerButtons Flag, Xbox360Button Button)[] ButtonMap =
    {
        (ControllerButtons.Cross, Xbox360Button.A),
        (ControllerButtons.Circle, Xbox360Button.B),
        (ControllerButtons.Square, Xbox360Button.X),
        (ControllerButtons.Triangle, Xbox360Button.Y),
        (ControllerButtons.L1, Xbox360Button.LeftShoulder),
        (ControllerButtons.R1, Xbox360Button.RightShoulder),
        (ControllerButtons.L3, Xbox360Button.LeftThumb),
        (ControllerButtons.R3, Xbox360Button.RightThumb),
        (ControllerButtons.Options, Xbox360Button.Start),
        (ControllerButtons.Share, Xbox360Button.Back),
        (ControllerButtons.PS, Xbox360Button.Guide),
        (ControllerButtons.Touchpad, Xbox360Button.Guide)
    };

    private readonly IXbox360Controller _controller;

    public Xbox360VirtualController(ViGEmClient client, IXbox360Controller controller)
        : base(client, controller)
    {
        _controller = controller;
    }

    public override string DisplayName => "Xbox 360 (modo de compatibilidade)";

    protected override void Apply(ControllerFrame frame)
    {
        foreach (var (flag, button) in ButtonMap)
            _controller.SetButtonState(button, frame.Has(flag));

        _controller.SetButtonState(Xbox360Button.Up, frame.DPadUp);
        _controller.SetButtonState(Xbox360Button.Down, frame.DPadDown);
        _controller.SetButtonState(Xbox360Button.Left, frame.DPadLeft);
        _controller.SetButtonState(Xbox360Button.Right, frame.DPadRight);

        _controller.SetAxisValue(Xbox360Axis.LeftThumbX, ToXboxAxis(frame.LeftX));
        _controller.SetAxisValue(Xbox360Axis.LeftThumbY, ToXboxAxis(frame.LeftY));
        _controller.SetAxisValue(Xbox360Axis.RightThumbX, ToXboxAxis(frame.RightX));
        _controller.SetAxisValue(Xbox360Axis.RightThumbY, ToXboxAxis(frame.RightY));
        _controller.SetSliderValue(Xbox360Slider.LeftTrigger, frame.LeftTrigger);
        _controller.SetSliderValue(Xbox360Slider.RightTrigger, frame.RightTrigger);
    }

    private static short ToXboxAxis(byte value)
    {
        var normalised = (value - 128) / 127.0;
        return (short)Math.Clamp((int)Math.Round(normalised * 32767.0), short.MinValue, short.MaxValue);
    }
}
