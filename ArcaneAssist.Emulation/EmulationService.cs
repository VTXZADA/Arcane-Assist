using ArcaneAssist.Core.Emulation;
using ArcaneAssist.Core.Input;
using ArcaneAssist.Core.Models;
using ArcaneAssist.Core.Services;

namespace ArcaneAssist.Emulation;

public sealed class EmulationService : IEmulationService
{
    private readonly IInputService _input;
    private readonly IVirtualControllerFactory _factory;
    private readonly IAppLogger _logger;
    private readonly object _controllerLock = new();
    private readonly SemaphoreSlim _operationGate = new(1, 1);

    private IVirtualController? _controller;
    private int _stateValue = (int)EmulationState.Inactive;
    private string? _lastError;
    private Profile? _profile;
    private VirtualControllerType _type = VirtualControllerType.DualShock4;
    private string _activeProfileName = string.Empty;
    private int _desiredActive;
    private int _generation;
    private int _recovering;
    private CancellationTokenSource? _recoveryCts;
    private bool _disposed;

    public EmulationService(IInputService input, IVirtualControllerFactory factory, IAppLogger logger)
    {
        _input = input;
        _factory = factory;
        _logger = logger;
        _input.FrameReady += OnFrame;
        _input.Fault += OnInputFault;
    }

    public event EventHandler<EmulationStateChangedEventArgs>? StateChanged;

    public EmulationState State => (EmulationState)Volatile.Read(ref _stateValue);
    public bool IsActive => State == EmulationState.Active;
    public string? LastError => Volatile.Read(ref _lastError);
    public string BackendName => _type == VirtualControllerType.Xbox360
        ? "Xbox 360 (ViGEmBus)"
        : "DualShock 4 (ViGEmBus)";
    public string ActiveProfileName => Volatile.Read(ref _activeProfileName);

    public DriverProbeResult ProbeDriver() => _factory.Probe();

    public void UpdateProfile(Profile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var snapshot = profile.Clone();
        snapshot.Normalize();
        _profile = snapshot;
        _input.ApplyProfile(snapshot);
    }

    public async Task ActivateAsync(Profile profile, VirtualControllerType type, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            if (State is EmulationState.Active or EmulationState.Starting or EmulationState.Recovering)
                return;

            if (!_input.IsRunning)
                throw new InvalidOperationException("O serviço de captura de entrada não está em execução.");

            if (!_input.KeyboardHookOperational || !_input.MouseHookOperational)
                throw new InvalidOperationException(
                    "Não foi possível inicializar a captura global de teclado e mouse. Feche outros programas que interceptam entrada e reinicie o Arcane Assist.");

            var probe = _factory.Probe();
            if (!probe.IsAvailable)
                throw new InvalidOperationException(probe.Message);

            _recoveryCts?.Cancel();
            _recoveryCts?.Dispose();
            _recoveryCts = new CancellationTokenSource();

            Interlocked.Increment(ref _generation);
            var generation = Volatile.Read(ref _generation);
            Interlocked.Exchange(ref _desiredActive, 1);
            Interlocked.Exchange(ref _recovering, 0);
            Volatile.Write(ref _lastError, null);

            var snapshot = profile.Clone();
            snapshot.Normalize();
            _profile = snapshot;
            _type = type;
            Volatile.Write(ref _activeProfileName, snapshot.Name);
            _input.ApplyProfile(snapshot);

            SetState(EmulationState.Starting, "Verificando o driver e preparando o controle virtual.");
            _logger.Info($"Ativando controle virtual ({type}) com o perfil '{snapshot.Name}'.");

            IVirtualController? created = null;
            try
            {
                created = await Task.Run(() =>
                {
                    var controller = _factory.Create(type);
                    controller.Connect();
                    controller.Submit(ControllerFrame.Neutral);
                    return controller;
                }, cancellationToken).ConfigureAwait(false);

                cancellationToken.ThrowIfCancellationRequested();

                if (Volatile.Read(ref _generation) != generation || Volatile.Read(ref _desiredActive) == 0)
                {
                    created.Dispose();
                    created = null;
                    return;
                }

                IVirtualController? previous;
                lock (_controllerLock)
                {
                    if (Volatile.Read(ref _generation) != generation || Volatile.Read(ref _desiredActive) == 0)
                    {
                        created.Dispose();
                        created = null;
                        return;
                    }
                    previous = _controller;
                    _controller = created;
                }

                if (previous is not null)
                {
                    try { previous.Dispose(); } catch { }
                }

                _input.SetEmulationActive(true);
                SetState(EmulationState.Active, "Controle virtual ativo e recebendo entradas.");
                _logger.Info($"Controle virtual ativo: {created.DisplayName}.");
            }
            catch
            {
                created?.Dispose();
                throw;
            }
        }
        catch (OperationCanceledException)
        {
            Interlocked.Exchange(ref _desiredActive, 0);
            _input.SetEmulationActive(false);
            CleanupController();
            SetState(EmulationState.Inactive, "Ativação cancelada.");
            throw;
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref _desiredActive, 0);
            _input.SetEmulationActive(false);
            CleanupController();
            Volatile.Write(ref _lastError, ex.Message);
            SetState(EmulationState.Error, "Não foi possível ativar o controle virtual.", ex.Message);
            _logger.Error("Falha ao ativar o controle virtual.", ex);
            throw;
        }
        finally
        {
            _operationGate.Release();
        }
    }

    public async Task DeactivateAsync(string reason = "Desativado pelo usuário")
    {
        await _operationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            Interlocked.Exchange(ref _desiredActive, 0);
            Interlocked.Increment(ref _generation);
            Interlocked.Exchange(ref _recovering, 0);
            _recoveryCts?.Cancel();

            if (State is EmulationState.Inactive)
            {
                _input.SetEmulationActive(false);
                return;
            }

            SetState(EmulationState.Stopping, reason);
            _input.SetEmulationActive(false);

            var controller = TakeController();
            if (controller is not null)
            {
                try { controller.Submit(ControllerFrame.Neutral); } catch { }
                await Task.Run(() =>
                {
                    try { controller.Reset(); } catch { }
                    try { controller.Disconnect(); } catch { }
                    try { controller.Dispose(); } catch { }
                }).ConfigureAwait(false);
            }

            Volatile.Write(ref _activeProfileName, string.Empty);
            SetState(EmulationState.Inactive, reason);
            _logger.Info($"Controle virtual desativado. Motivo: {reason}.");
        }
        catch (Exception ex)
        {
            Volatile.Write(ref _lastError, ex.Message);
            SetState(EmulationState.Error, "Falha ao desativar o controle virtual.", ex.Message);
            _logger.Error("Falha ao desativar o controle virtual.", ex);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    public async Task RestartAsync(Profile profile, VirtualControllerType type, CancellationToken cancellationToken = default)
    {
        await DeactivateAsync("Reiniciando o dispositivo virtual.").ConfigureAwait(false);
        await ActivateAsync(profile, type, cancellationToken).ConfigureAwait(false);
    }

    private void OnFrame(ControllerFrame frame)
    {
        var controller = Volatile.Read(ref _controller);
        if (controller is null || State != EmulationState.Active) return;

        try
        {
            controller.Submit(frame);
        }
        catch (Exception ex)
        {
            if (Interlocked.CompareExchange(ref _recovering, 1, 0) != 0) return;

            _logger.Error("Falha ao enviar um relatório ao controle virtual.", ex);
            _input.SetEmulationActive(false);

            var generation = Volatile.Read(ref _generation);
            if (Volatile.Read(ref _desiredActive) == 0)
            {
                Interlocked.Exchange(ref _recovering, 0);
                return;
            }

            SetState(EmulationState.Recovering, "Conexão com o controle virtual perdida. Tentando reconectar...", ex.Message);
            var token = _recoveryCts?.Token ?? CancellationToken.None;
            _ = Task.Run(() => RecoverAsync(generation, token, ex.Message));
        }
    }

    private async Task RecoverAsync(int generation, CancellationToken token, string cause)
    {
        try
        {
            for (var attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(700 * attempt), token).ConfigureAwait(false);
                    if (token.IsCancellationRequested ||
                        string.IsNullOrEmpty(ActiveProfileName) ||
                        Volatile.Read(ref _generation) != generation ||
                        Volatile.Read(ref _desiredActive) == 0)
                        return;

                    var snapshot = _profile;
                    if (snapshot is null) return;

                    var controller = await Task.Run(() =>
                    {
                        var created = _factory.Create(_type);
                        created.Connect();
                        created.Submit(ControllerFrame.Neutral);
                        return created;
                    }, token).ConfigureAwait(false);

                    IVirtualController? old;
                    lock (_controllerLock)
                    {
                        if (token.IsCancellationRequested ||
                            Volatile.Read(ref _generation) != generation ||
                            Volatile.Read(ref _desiredActive) == 0)
                        {
                            controller.Dispose();
                            return;
                        }

                        old = _controller;
                        _controller = controller;
                    }

                    if (old is not null)
                    {
                        try { old.Dispose(); } catch { }
                    }

                    _input.ApplyProfile(snapshot);
                    _input.SetEmulationActive(true);
                    SetState(EmulationState.Active, "Controle virtual reconectado.");
                    _logger.Info("Controle virtual reconectado automaticamente.");
                    return;
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _logger.Warn($"Tentativa {attempt} de reconexão falhou: {ex.Message}");
                }
            }

            if (Volatile.Read(ref _generation) == generation)
            {
                Interlocked.Exchange(ref _desiredActive, 0);
                _input.SetEmulationActive(false);
                CleanupController();
                Volatile.Write(ref _lastError, $"A conexão foi perdida e não pôde ser restaurada. Causa inicial: {cause}");
                SetState(EmulationState.Error, "Não foi possível reconectar o controle virtual.",
                    $"A conexão foi perdida e não pôde ser restaurada. Causa inicial: {cause}");
            }
        }
        finally
        {
            Interlocked.Exchange(ref _recovering, 0);
        }
    }

    private void OnInputFault(string message)
    {
        _logger.Error($"Falha crítica na captura de entrada: {message}");
        if (State is not (EmulationState.Active or EmulationState.Starting or EmulationState.Recovering)) return;

        Interlocked.Exchange(ref _desiredActive, 0);
        Interlocked.Increment(ref _generation);
        _recoveryCts?.Cancel();
        _input.SetEmulationActive(false);
        var controller = TakeController();
        if (controller is not null)
        {
            _ = Task.Run(() =>
            {
                try { controller.Dispose(); } catch { }
            });
        }

        Volatile.Write(ref _lastError, message);
        SetState(EmulationState.Error, "A captura de entrada falhou. O controle virtual foi desativado por segurança.", message);
    }

    private IVirtualController? TakeController()
    {
        lock (_controllerLock)
        {
            var controller = _controller;
            _controller = null;
            return controller;
        }
    }

    private void CleanupController()
    {
        var controller = TakeController();
        if (controller is null) return;
        try { controller.Reset(); } catch { }
        try { controller.Disconnect(); } catch { }
        try { controller.Dispose(); } catch { }
    }

    private void SetState(EmulationState state, string message, string? error = null)
    {
        Volatile.Write(ref _stateValue, (int)state);
        if (error is not null)
            Volatile.Write(ref _lastError, error);
        else if (state is EmulationState.Active or EmulationState.Inactive)
            Volatile.Write(ref _lastError, null);

        try
        {
            StateChanged?.Invoke(this, new EmulationStateChangedEventArgs(state, message, error));
        }
        catch (Exception ex)
        {
            _logger.Error("Falha no tratador de estado da emulação.", ex);
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(EmulationService));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _input.FrameReady -= OnFrame;
        _input.Fault -= OnInputFault;
        Interlocked.Exchange(ref _desiredActive, 0);
        Interlocked.Increment(ref _generation);
        _recoveryCts?.Cancel();
        _input.SetEmulationActive(false);
        CleanupController();
        _recoveryCts?.Dispose();
        _operationGate.Dispose();
    }
}
