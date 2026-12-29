using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Microsoft.Extensions.Time.Testing;
using StreamWall.Core.Config;
using StreamWall.Core.Diagnostics;
using StreamWall.Core.Presentation;
using StreamWall.Core.Vpn;

namespace StreamWall.Core.Tests;

/// <summary>ExpressVPN with StreamWall: when it connects, and above all when pages may load.</summary>
public sealed class VpnServiceTests
{
    private static readonly VpnConfig On = new() { AutoConnect = true };

    private readonly FakeTimeProvider _time = new();
    private readonly FakeVpnClient _client = new();
    private readonly ListSink _sink = new();

    private VpnService Create() => new(_client, _time, new DiagLog(_sink, new LogRedactor(Pseudonymizer.Ephemeral())));

    private static void Eventually(Func<bool> condition, string what) =>
        SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(5)).Should().BeTrue(what);

    private static void Reaches(VpnService vpn, VpnStatus status) =>
        Eventually(() => vpn.State.Status == status, $"it should reach {status}, not stay {vpn.State}");

    private VpnService Connected(VpnConfig? config = null)
    {
        VpnService vpn = Create();
        vpn.Apply(config ?? On);
        Eventually(() => _client.Connects == 1, "it asks to connect");
        _client.Report(VpnReading.Connecting);
        _client.Report(VpnReading.Connected);
        Reaches(vpn, VpnStatus.Connected);
        return vpn;
    }

    // ---- Settings ----

    [Fact]
    public void EverySettingHasASafeDefaultAndRoundTrips()
    {
        ConfigRules.Normalize(new AppConfig()).Vpn.Should().Be(new VpnConfig { AutoConnect = false, HoldPages = true, DisconnectOnExit = true });
        foreach (bool auto in new[] { true, false })
        foreach (bool hold in new[] { true, false })
        foreach (bool disconnect in new[] { true, false })
        {
            var vpn = new VpnConfig { AutoConnect = auto, HoldPages = hold, DisconnectOnExit = disconnect };
            string json = ConfigDocument.Serialize(ConfigRules.Normalize(new AppConfig { Vpn = vpn }));
            ConfigDocument.TryParse(json, out AppConfig back, out _).Should().BeTrue();
            back.Vpn.Should().Be(vpn);
        }
    }

    [Theory]
    [InlineData("""{"browser":{"tabs":[]}}""")]
    [InlineData("""{"vpn":null}""")]
    public void AnOlderOrDamagedConfigLeavesTheVpnAlone(string json)
    {
        ConfigDocument.TryParse(json, out AppConfig c, out _).Should().BeTrue();
        ConfigRules.Normalize(c).Vpn.Should().Be(new VpnConfig());
    }

    [Fact]
    public void OffNeverTouchesTheVpnOrHoldsPages()
    {
        using VpnService vpn = Create();
        vpn.Apply(new VpnConfig());
        vpn.Retry();
        (_client.Watches, _client.Connects, vpn.HoldsPages, vpn.State.Status).Should().Be((0, 0, false, VpnStatus.Off));
    }

    // ---- Connecting ----

    [Fact]
    public void PagesAreHeldBeforeApplyReturnsAndReleasedOnlyOnceConnected()
    {
        using VpnService vpn = Create();
        vpn.Apply(On);
        vpn.HoldsPages.Should().BeTrue("no page may start ahead of the VPN");
        Eventually(() => _client.Connects == 1, "it asks to connect");
        _client.EnsuredRunning.Should().Be(1);
        _client.Report(VpnReading.Connecting);
        Reaches(vpn, VpnStatus.Connecting);
        vpn.HoldsPages.Should().BeTrue();
        _client.Report(VpnReading.Connected);
        Reaches(vpn, VpnStatus.Connected);
        vpn.HoldsPages.Should().BeFalse();
    }

    [Fact]
    public async Task AnExistingConnectionIsUsedAndLeftAloneOnQuit()
    {
        _client.First = VpnReading.Connected;
        using VpnService vpn = Create();
        vpn.Apply(On);
        Reaches(vpn, VpnStatus.Connected);
        await vpn.QuitAsync();
        (_client.Connects, _client.Disconnects).Should().Be((0, 0));
    }

    [Fact]
    public void WithHoldPagesOffPagesNeverWait()
    {
        using VpnService vpn = Create();
        vpn.Apply(On with { HoldPages = false });
        vpn.HoldsPages.Should().BeFalse();
        vpn.Apply(On);
        vpn.HoldsPages.Should().BeTrue("turning it on applies at once");
    }

    [Theory]
    [InlineData(VpnReading.Connecting)]
    [InlineData(VpnReading.Disconnecting)]
    [InlineData(VpnReading.Disconnected)]
    [InlineData(VpnReading.Unknown)]
    public void AnythingButConnectedHoldsPagesAgain(VpnReading reading)
    {
        using VpnService vpn = Connected();
        _client.Report(reading);
        Eventually(() => vpn.HoldsPages, "a drop holds pages");
        _client.Report(VpnReading.Connected);
        Eventually(() => !vpn.HoldsPages, "reconnecting releases them");
        _client.Connects.Should().Be(1, "it never fights a VPN the user disconnected");
    }

    [Fact]
    public void RetryConnectsAgainAfterADisconnect()
    {
        using VpnService vpn = Connected();
        _client.Report(VpnReading.Disconnected);
        Reaches(vpn, VpnStatus.Disconnected);
        _client.First = VpnReading.Disconnected;
        vpn.Retry();
        Eventually(() => _client.Connects == 2, "Retry connects");
    }

    // ---- Problems ----

    [Fact]
    public void NotInstalledSaysSoHoldsPagesAndRetryFindsItOnceInstalled()
    {
        _client.IsInstalled = false;
        using VpnService vpn = Create();
        vpn.Apply(On);
        Reaches(vpn, VpnStatus.NotInstalled);
        (vpn.HoldsPages, _client.Watches, _client.Connects).Should().Be((true, 0, 0));
        VpnDisplay.From(vpn.State, vpn.HoldsPages).Banner.Should().Contain("not found on this PC");

        _client.IsInstalled = true;
        vpn.Retry();
        Eventually(() => _client.Connects == 1, "Retry finds it");
    }

    [Fact]
    public void NotSignedInIsReportedWithoutRetrying()
    {
        _client.ConnectError = new VpnClientException(VpnProblem.NotSignedIn, "exit code 1");
        using VpnService vpn = Create();
        vpn.Apply(On);
        Reaches(vpn, VpnStatus.Error);
        (vpn.State.Problem, vpn.HoldsPages, _client.Connects).Should().Be((VpnProblem.NotSignedIn, true, 1));
    }

    [Fact]
    public void ARefusedConnectIsTriedAFewTimesThenReported()
    {
        _client.ConnectError = new VpnClientException(VpnProblem.ConnectFailed, "exit code 1");
        using VpnService vpn = Create();
        vpn.Apply(On);
        for (int tries = 1; tries < VpnService.ConnectTries; tries++)
        {
            Eventually(() => _client.Connects == tries, $"try {tries}");
            vpn.State.Status.Should().Be(VpnStatus.Connecting);
            Thread.Sleep(20); // the delay is registered just after the failed call returns
            _time.Advance(VpnService.ConnectRetryDelay);
        }
        Reaches(vpn, VpnStatus.Error);
        (vpn.State.Problem, _client.Connects).Should().Be((VpnProblem.ConnectFailed, VpnService.ConnectTries));
    }

    [Fact]
    public void ConnectingThatNeverFinishesTimesOutAndALateConnectionStillCounts()
    {
        using VpnService vpn = Create();
        vpn.Apply(On);
        Eventually(() => _client.Connects == 1, "it asks to connect");
        _client.Report(VpnReading.Connecting);
        Thread.Sleep(20);
        _time.Advance(VpnService.ConnectTimeout);
        Reaches(vpn, VpnStatus.Error);
        (vpn.State.Problem, vpn.HoldsPages).Should().Be((VpnProblem.TimedOut, true));
        _client.Report(VpnReading.Connected);
        Reaches(vpn, VpnStatus.Connected);
        vpn.HoldsPages.Should().BeFalse();
    }

    [Fact]
    public void GivingUpWhileConnectingIsReported()
    {
        using VpnService vpn = Create();
        vpn.Apply(On);
        Eventually(() => _client.Connects == 1, "it asks to connect");
        _client.Report(VpnReading.Connecting);
        _client.Report(VpnReading.Disconnected);
        Reaches(vpn, VpnStatus.Error);
        vpn.State.Problem.Should().Be(VpnProblem.ConnectFailed);
    }

    [Fact]
    public void WhenTheVpnAppStopsReportingPagesAreHeldAndItWatchesAgain()
    {
        using VpnService vpn = Connected();
        _client.First = VpnReading.Connected;
        _client.EndWatch();
        Reaches(vpn, VpnStatus.Error);
        (vpn.State.Problem, vpn.HoldsPages).Should().Be((VpnProblem.NotResponding, true));
        Thread.Sleep(20);
        _time.Advance(VpnService.WatchRetryDelay);
        Reaches(vpn, VpnStatus.Connected);
        (_client.EnsuredRunning, _client.Connects).Should().Be((1, 1), "it does not reopen an app the user closed");
    }

    // ---- Load anyway, off, quit ----

    [Fact]
    public void LoadAnywayReleasesPagesUntilTheNextConnection()
    {
        _client.IsInstalled = false;
        using VpnService vpn = Create();
        vpn.Apply(On);
        Reaches(vpn, VpnStatus.NotInstalled);
        vpn.LoadPagesAnyway();
        vpn.HoldsPages.Should().BeFalse();
        _sink.All.Should().Contain("without the VPN");

        _client.IsInstalled = true;
        vpn.Retry();
        vpn.HoldsPages.Should().BeTrue("Retry waits for the VPN again");
    }

    [Fact]
    public async Task TurningItOffReleasesPagesAndLeavesTheConnection()
    {
        using VpnService vpn = Connected();
        _client.Report(VpnReading.Disconnected);
        Reaches(vpn, VpnStatus.Disconnected);
        vpn.Apply(On with { AutoConnect = false });
        (vpn.State.Status, vpn.HoldsPages).Should().Be((VpnStatus.Off, false));
        await vpn.QuitAsync();
        _client.Disconnects.Should().Be(0);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task QuittingDisconnectsOnlyIfSetTo(bool setting, int disconnects)
    {
        using VpnService vpn = Connected(On with { DisconnectOnExit = setting, HoldPages = false });
        bool heldFirst = false;
        _client.OnDisconnect = () => heldFirst = vpn.HoldsPages;
        await vpn.QuitAsync();
        await vpn.QuitAsync();
        _client.Disconnects.Should().Be(disconnects);
        heldFirst.Should().Be(setting, "pages stop before the VPN goes");
    }

    [Fact]
    public async Task AFailedDisconnectDoesNotStopQuitting()
    {
        using VpnService vpn = Connected();
        _client.OnDisconnect = () => throw new InvalidOperationException("boom");
        await vpn.QuitAsync();
        _sink.All.Should().Contain("disconnect on quit failed");
    }

    // ---- What the control panel shows ----

    [Fact]
    public void EveryStateHasTextAndTheRightButtons()
    {
        foreach (VpnStatus status in Enum.GetValues<VpnStatus>())
        foreach (bool holds in new[] { true, false })
        {
            VpnDisplay d = VpnDisplay.From(new VpnState(status), holds);
            d.Text.Should().NotBeEmpty();
            d.IsOff.Should().Be(status == VpnStatus.Off);
            d.IsGood.Should().Be(status == VpnStatus.Connected);
            d.CanRetry.Should().Be(status is VpnStatus.NotInstalled or VpnStatus.Disconnected or VpnStatus.Error);
            if (d.CanRetry)
                d.HasBanner.Should().BeTrue();
            if (status is not (VpnStatus.Off or VpnStatus.Connected))
                d.CanLoadAnyway.Should().Be(holds);
        }
        Enum.GetValues<VpnProblem>().Select(p => VpnDisplay.From(new VpnState(VpnStatus.Error, p), true).Banner)
            .Should().OnlyHaveUniqueItems();
    }

    private sealed class FakeVpnClient : IVpnClient
    {
        private volatile Channel<VpnReading>? _watch;

        public bool IsInstalled { get; set; } = true;
        public VpnReading First { get; set; } = VpnReading.Disconnected;
        public Exception? ConnectError { get; set; }
        public Action? OnDisconnect { get; set; }
        public int EnsuredRunning { get; private set; }
        public int Watches { get; private set; }
        public int Connects { get; private set; }
        public int Disconnects { get; private set; }

        public void Report(VpnReading reading) => _watch!.Writer.TryWrite(reading);

        public void EndWatch() => _watch!.Writer.Complete();

        public Task EnsureRunningAsync(CancellationToken cancellationToken)
        {
            EnsuredRunning++;
            return Task.CompletedTask;
        }

        public async IAsyncEnumerable<VpnReading> WatchAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Watches++;
            var watch = Channel.CreateUnbounded<VpnReading>();
            _watch = watch;
            yield return First;
            await foreach (VpnReading r in watch.Reader.ReadAllAsync(cancellationToken))
                yield return r;
        }

        public Task ConnectAsync(CancellationToken cancellationToken)
        {
            Connects++;
            return ConnectError is null ? Task.CompletedTask : Task.FromException(ConnectError);
        }

        public Task DisconnectAsync(CancellationToken cancellationToken)
        {
            Disconnects++;
            OnDisconnect?.Invoke();
            return Task.CompletedTask;
        }
    }
}
