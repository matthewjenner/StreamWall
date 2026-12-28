namespace StreamWall.Core.Config;

/// <summary>ExpressVPN with StreamWall (Settings). Off by default: the app never touches a VPN unasked.</summary>
public sealed record VpnConfig
{
    /// <summary>Connect ExpressVPN when StreamWall opens, at the location and protocol it already has.</summary>
    public bool AutoConnect { get; init; }

    /// <summary>With <see cref="AutoConnect"/>: load no page until the VPN is connected, and stop them if it drops.</summary>
    public bool HoldPages { get; init; } = true;

    /// <summary>With <see cref="AutoConnect"/>: disconnect on quit, only if StreamWall made the connection.</summary>
    public bool DisconnectOnExit { get; init; } = true;
}
