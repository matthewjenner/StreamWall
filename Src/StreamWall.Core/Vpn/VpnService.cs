using StreamWall.Core.Config;
using StreamWall.Core.Diagnostics;

namespace StreamWall.Core.Vpn;

public enum VpnStatus
{
    /// <summary>The setting is off: StreamWall ignores the VPN.</summary>
    Off,
    NotInstalled,
    Starting,
    Connecting,
    Connected,
    Disconnecting,
    Disconnected,
    Error,
}

/// <param name="Problem">What went wrong, for <see cref="VpnStatus.Error"/>.</param>
public sealed record VpnState(VpnStatus Status, VpnProblem? Problem = null);

/// <summary>
/// Connects the VPN with StreamWall (Settings) and says whether pages may load. It connects once per
/// launch, setting change or Retry: a VPN the user disconnects themselves stays disconnected.
/// Anything other than a reported "connected" holds pages, so an unknown state never leaks.
/// </summary>
/// <remarks>Runs on the UI thread, like <see cref="Updates.UpdateService"/>: every await resumes there.</remarks>
public sealed class VpnService(IVpnClient client, TimeProvider time, DiagLog log) : IDisposable
{
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(45);
    public static readonly TimeSpan DisconnectTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Between connect attempts: a VPN app that was just started refuses the first ones.</summary>
    public static readonly TimeSpan ConnectRetryDelay = TimeSpan.FromSeconds(3);
    public const int ConnectTries = 5;

    /// <summary>Before watching again after the VPN app stopped reporting (restarted, updated).</summary>
    public static readonly TimeSpan WatchRetryDelay = TimeSpan.FromSeconds(5);

    private VpnConfig _config = new();
    private CancellationTokenSource? _run;
    private CancellationTokenSource? _attempt;
    private bool _wantConnect;
    private bool _sawConnecting;
    private bool _connectedByUs;
    private bool _loadAnyway;
    private bool _quitting;

    public VpnState State { get; private set; } = new(VpnStatus.Off);

    /// <summary>True while no page may load.</summary>
    public bool HoldsPages { get; private set; }

    /// <summary>The state or <see cref="HoldsPages"/> changed.</summary>
    public event Action? Changed;

    /// <summary>Follows the settings. Holds pages before it returns, so call it before any page loads.</summary>
    public void Apply(VpnConfig config)
    {
        if (_quitting || config == _config)
            return;
        bool was = _config.AutoConnect;
        _config = config;
        if (config.AutoConnect && !was)
        {
            Begin();
        }
        else if (!config.AutoConnect && was)
        {
            // Stop following it, and leave the connection as it is.
            StopRun();
            _connectedByUs = false;
            Set(new VpnState(VpnStatus.Off));
        }
        else
        {
            Set(State);
        }
    }

    /// <summary>Connects again (the banner's Retry / Connect).</summary>
    public void Retry()
    {
        if (_config.AutoConnect && !_quitting)
            Begin();
    }

    /// <summary>Lets pages load without the VPN, until it next connects.</summary>
    public void LoadPagesAnyway()
    {
        if (!HoldsPages || _quitting)
            return;
        _loadAnyway = true;
        log.VpnOverridden();
        Set(State);
    }

    /// <summary>On quit: stops pages, then disconnects a connection StreamWall made (Settings).</summary>
    public async Task QuitAsync()
    {
        bool disconnect = _config is { AutoConnect: true, DisconnectOnExit: true } && _connectedByUs;
        _quitting = true;
        _connectedByUs = false;
        StopRun();
        if (!disconnect)
            return;
        // Pages go first, so none carries on without the VPN.
        Set(new VpnState(VpnStatus.Disconnecting));
        try
        {
            using var timeout = new CancellationTokenSource(DisconnectTimeout, time);
            await client.DisconnectAsync(timeout.Token);
            log.VpnDisconnectedOnQuit();
        }
        catch (Exception ex)
        {
            // Quitting goes on either way.
            log.VpnFailed("disconnect on quit", ex);
        }
    }

    private void Begin()
    {
        StopRun();
        _loadAnyway = false;
        _wantConnect = true;
        _run = new CancellationTokenSource();
        Set(new VpnState(VpnStatus.Starting));
        _ = RunAsync(_run.Token);
    }

    private void StopRun()
    {
        EndAttempt();
        // Canceled, not disposed: work still unwinding reads its token.
        _run?.Cancel();
        _run = null;
    }

    private async Task RunAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                if (!client.IsInstalled)
                {
                    Set(new VpnState(VpnStatus.NotInstalled));
                    return;
                }
                // Only to connect: never reopen a VPN app the user closed.
                if (_wantConnect)
                    await client.EnsureRunningAsync(stop);
                await foreach (VpnReading reading in client.WatchAsync(stop))
                {
                    if (stop.IsCancellationRequested)
                        return;
                    Read(reading, stop);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                if (stop.IsCancellationRequested)
                    return;
                log.VpnFailed("watch", ex);
            }
            if (stop.IsCancellationRequested)
                return;
            EndAttempt();
            Set(new VpnState(VpnStatus.Error, VpnProblem.NotResponding));
            try
            {
                await Task.Delay(WatchRetryDelay, time, stop);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private void Read(VpnReading reading, CancellationToken stop)
    {
        switch (reading)
        {
            case VpnReading.Connected:
                EndAttempt();
                _wantConnect = false;
                _loadAnyway = false;
                Set(new VpnState(VpnStatus.Connected));
                break;
            case VpnReading.Connecting:
                _sawConnecting = true;
                Set(new VpnState(VpnStatus.Connecting));
                break;
            case VpnReading.Disconnecting:
                Set(new VpnState(VpnStatus.Disconnecting));
                break;
            case VpnReading.Disconnected when _wantConnect:
                _wantConnect = false;
                _ = ConnectAsync(stop);
                break;
            case VpnReading.Disconnected when _attempt is not null:
                // It was connecting and gave up (or the user canceled it in the VPN app).
                if (_sawConnecting)
                    Fail(VpnProblem.ConnectFailed);
                break;
            case VpnReading.Disconnected:
                _connectedByUs = false;
                // Keep the reason on screen rather than a bare "disconnected".
                if (State.Status != VpnStatus.Error || State.Problem == VpnProblem.NotResponding)
                    Set(new VpnState(VpnStatus.Disconnected));
                break;
            default:
                Set(new VpnState(VpnStatus.Error, VpnProblem.NotResponding));
                break;
        }
    }

    private async Task ConnectAsync(CancellationToken stop)
    {
        var attempt = CancellationTokenSource.CreateLinkedTokenSource(stop);
        _attempt = attempt;
        _sawConnecting = false;
        _connectedByUs = true;
        Set(new VpnState(VpnStatus.Connecting));
        using var timeout = new CancellationTokenSource(ConnectTimeout, time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(attempt.Token, timeout.Token);
        try
        {
            for (int tries = 1; ; tries++)
            {
                try
                {
                    await client.ConnectAsync(either.Token);
                    break;
                }
                catch (VpnClientException ex) when (ex.Problem == VpnProblem.ConnectFailed && tries < ConnectTries)
                {
                    await Task.Delay(ConnectRetryDelay, time, either.Token);
                }
            }
            // Accepted; the watch ends this attempt once connected.
            await Task.Delay(Timeout.InfiniteTimeSpan, time, either.Token);
        }
        catch (OperationCanceledException)
        {
            if (_attempt == attempt && !attempt.IsCancellationRequested)
                Fail(VpnProblem.TimedOut);
        }
        catch (Exception ex)
        {
            if (_attempt != attempt || attempt.IsCancellationRequested)
                return;
            log.VpnFailed("connect", ex);
            _connectedByUs = false;
            Fail((ex as VpnClientException)?.Problem ?? VpnProblem.NotResponding);
        }
    }

    private void Fail(VpnProblem problem)
    {
        EndAttempt();
        // After a timeout it may still connect, and then it is still ours to disconnect.
        if (problem != VpnProblem.TimedOut)
            _connectedByUs = false;
        Set(new VpnState(VpnStatus.Error, problem));
    }

    private void EndAttempt()
    {
        CancellationTokenSource? attempt = _attempt;
        _attempt = null;
        attempt?.Cancel();
    }

    private void Set(VpnState state)
    {
        bool holds = _config is { AutoConnect: true, HoldPages: true } && state.Status != VpnStatus.Connected && !_loadAnyway
            || _quitting && state.Status == VpnStatus.Disconnecting;
        if (state == State && holds == HoldsPages)
            return;
        if (state != State)
            log.VpnChanged(state.Status.ToString() + (state.Problem is { } p ? " (" + p + ")" : ""));
        State = state;
        HoldsPages = holds;
        Changed?.Invoke();
    }

    public void Dispose()
    {
        _quitting = true;
        StopRun();
    }
}
