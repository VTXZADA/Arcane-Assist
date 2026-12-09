using ArcaneAssist.Core.Models;

namespace ArcaneAssist.Core.Emulation;

public sealed record DriverProbeResult(bool IsAvailable, string Message, string? DriverVersion = null)
{
    public static DriverProbeResult Unavailable(string message) => new(false, message);
}

public sealed record EmulationStateChangedEventArgs(
    EmulationState State,
    string Message,
    string? Error = null);

public interface IVirtualController : IDisposable
{
    string DisplayName { get; }
    bool IsConnected { get; }
    void Connect();
    void Disconnect();
    void Submit(ControllerFrame frame);
    void Reset();
}

public interface IVirtualControllerFactory
{
    DriverProbeResult Probe();
    IVirtualController Create(VirtualControllerType type);
}

public interface IEmulationService : IDisposable
{
    event EventHandler<EmulationStateChangedEventArgs>? StateChanged;

    EmulationState State { get; }
    bool IsActive { get; }
    string? LastError { get; }
    string BackendName { get; }
    string ActiveProfileName { get; }

    DriverProbeResult ProbeDriver();
    void UpdateProfile(Profile profile);
    Task ActivateAsync(Profile profile, VirtualControllerType type, CancellationToken cancellationToken = default);
    Task DeactivateAsync(string reason = "Desativado pelo usuário");
    Task RestartAsync(Profile profile, VirtualControllerType type, CancellationToken cancellationToken = default);
}
