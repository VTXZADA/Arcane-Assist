namespace ArcaneAssist.SystemIntegration;

/// <summary>
/// Prevents two copies of Arcane Assist from fighting over global hooks and virtual controllers.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\ArcaneAssist.SingleInstance";
    private const string EventName = @"Local\ArcaneAssist.Activate";
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _activateEvent;
    private readonly CancellationTokenSource _cts = new();
    private Thread? _listener;
    private bool _ownsMutex;

    public SingleInstance()
    {
        _mutex = new Mutex(true, MutexName, out _ownsMutex);
        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
    }

    public bool IsFirstInstance => _ownsMutex;

    public void StartListening(Action onActivate)
    {
        if (!_ownsMutex) return;

        _listener = new Thread(() =>
        {
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    if (_activateEvent.WaitOne(500))
                    {
                        if (_cts.IsCancellationRequested) break;
                        onActivate();
                    }
                }
                catch
                {
                    break;
                }
            }
        })
        {
            IsBackground = true,
            Name = "ArcaneAssist.ActivationListener"
        };
        _listener.Start();
    }

    public void NotifyExistingInstance()
    {
        try
        {
            _activateEvent.Set();
        }
        catch
        {
            // Best effort.
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _activateEvent.Set();
        if (_listener is not null && _listener.IsAlive)
            _listener.Join(800);

        _activateEvent.Dispose();
        if (_ownsMutex)
        {
            try { _mutex.ReleaseMutex(); } catch { }
        }
        _mutex.Dispose();
        _cts.Dispose();
    }
}
