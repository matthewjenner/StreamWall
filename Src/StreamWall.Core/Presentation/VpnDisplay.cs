using StreamWall.Core.Vpn;

namespace StreamWall.Core.Presentation;

public enum VpnTone
{
    Idle,
    Good,
    Busy,
    Problem,
}

/// <summary>
/// The VPN on the control panel: one line in the rail (always; idle while the setting is off) and a banner
/// when there is something to know or do. <see cref="Banner"/> null hides the banner.
/// </summary>
public sealed record VpnDisplay(string Text, VpnTone Tone, string? Banner, string? RetryText, bool CanLoadAnyway)
{
    /// <summary>The setting is off: the rail shows it grayed out.</summary>
    public bool IsOff => Tone == VpnTone.Idle;

    /// <summary>The rail item opens the VPN settings.</summary>
    public string Tip => Text + " (open VPN settings)";

    public bool HasBanner => Banner is not null;

    public bool CanRetry => RetryText is not null;

    public bool IsGood => Tone == VpnTone.Good;

    public bool IsBusy => Tone == VpnTone.Busy;

    public bool IsProblem => Tone == VpnTone.Problem;

    public static VpnDisplay From(VpnState state, bool holdsPages)
    {
        string paused = holdsPages ? " Pages are paused until it connects." : "";
        return state.Status switch
        {
            VpnStatus.Off => new("VPN off", VpnTone.Idle, null, null, false),
            VpnStatus.Connected => new("VPN connected", VpnTone.Good, null, null, false),
            VpnStatus.Starting => Waiting("VPN starting..."),
            VpnStatus.Connecting => Waiting("VPN connecting..."),
            VpnStatus.Disconnecting => Waiting("VPN disconnecting..."),
            VpnStatus.NotInstalled => new("VPN not installed", VpnTone.Problem,
                "ExpressVPN was not found on this PC. Install it and choose Retry, or turn the VPN off in Settings."
                    + (holdsPages ? " Pages are paused." : ""), "Retry", holdsPages),
            VpnStatus.Error => new("VPN problem", VpnTone.Problem, Explain(state.Problem) + paused, "Retry", holdsPages),
            _ => new("VPN disconnected", VpnTone.Problem, "ExpressVPN is disconnected." + paused, "Connect", holdsPages),
        };

        VpnDisplay Waiting(string text) =>
            new(text, VpnTone.Busy, holdsPages ? "Waiting for ExpressVPN. Pages load once it is connected." : null, null, holdsPages);
    }

    private static string Explain(VpnProblem? problem) => problem switch
    {
        VpnProblem.NotSignedIn => "ExpressVPN is not signed in. Open ExpressVPN, sign in, then choose Retry.",
        VpnProblem.TimedOut => "ExpressVPN is taking too long to connect. Check it in the ExpressVPN app, or choose Retry.",
        VpnProblem.ConnectFailed => "ExpressVPN could not connect. Check it in the ExpressVPN app, then choose Retry.",
        _ => "ExpressVPN is not responding. Check that the ExpressVPN app is running, then choose Retry.",
    };
}
