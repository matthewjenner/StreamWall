namespace StreamWall.Core.Vpn;

/// <summary>What the VPN app reports about its connection.</summary>
public enum VpnReading
{
    /// <summary>A state this version does not know: treated as not connected.</summary>
    Unknown,
    Disconnected,
    Connecting,
    Connected,
    Disconnecting,
}

/// <summary>Why the VPN is not up, when something went wrong.</summary>
public enum VpnProblem
{
    /// <summary>The VPN app refused or gave up connecting.</summary>
    ConnectFailed,

    /// <summary>Connecting took too long.</summary>
    TimedOut,

    /// <summary>Nobody is signed in to the VPN app.</summary>
    NotSignedIn,

    /// <summary>The VPN app could not be started or stopped reporting.</summary>
    NotResponding,
}

/// <summary>A VPN command failed. The message is ours (never the tool's raw output).</summary>
public sealed class VpnClientException(VpnProblem problem, string message) : Exception(message)
{
    public VpnProblem Problem { get; } = problem;
}

/// <summary>The installed VPN app (ExpressVPN in the app, a fake in demo mode and tests).</summary>
public interface IVpnClient
{
    /// <summary>Looked up each time, so installing it and choosing Retry works without a restart.</summary>
    bool IsInstalled { get; }

    /// <summary>Starts the VPN app if it is not running (it ignores connect requests otherwise).</summary>
    Task EnsureRunningAsync(CancellationToken cancellationToken);

    /// <summary>The state now, then every change, until canceled or the VPN app stops reporting.</summary>
    IAsyncEnumerable<VpnReading> WatchAsync(CancellationToken cancellationToken);

    /// <summary>Asks for a connection at the current location; <see cref="WatchAsync"/> reports the outcome.</summary>
    Task ConnectAsync(CancellationToken cancellationToken);

    Task DisconnectAsync(CancellationToken cancellationToken);
}
