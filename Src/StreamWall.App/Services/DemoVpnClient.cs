using System.Runtime.CompilerServices;
using System.Threading.Channels;
using StreamWall.Core.Vpn;

namespace StreamWall.App.Services;

/// <summary>Demo mode and UI tests: a pretend VPN, so neither ever touches the real one.</summary>
internal sealed class DemoVpnClient : IVpnClient
{
    private Channel<VpnReading>? _watch;
    private VpnReading _state = VpnReading.Disconnected;

    public bool IsInstalled { get; set; } = true;

    /// <summary>False leaves it at "connecting" until <see cref="Report"/>.</summary>
    public bool ConnectsAtOnce { get; set; } = true;

    public int Disconnects { get; private set; }

    public void Report(VpnReading reading)
    {
        _state = reading;
        _watch?.Writer.TryWrite(reading);
    }

    public Task EnsureRunningAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async IAsyncEnumerable<VpnReading> WatchAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var watch = Channel.CreateUnbounded<VpnReading>();
        _watch = watch;
        yield return _state;
        await foreach (VpnReading reading in watch.Reader.ReadAllAsync(cancellationToken))
            yield return reading;
    }

    public Task ConnectAsync(CancellationToken cancellationToken)
    {
        Report(VpnReading.Connecting);
        if (ConnectsAtOnce)
            Report(VpnReading.Connected);
        return Task.CompletedTask;
    }

    public Task DisconnectAsync(CancellationToken cancellationToken)
    {
        Disconnects++;
        Report(VpnReading.Disconnected);
        return Task.CompletedTask;
    }
}
