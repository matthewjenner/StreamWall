using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using StreamWall.Core.Vpn;

namespace StreamWall.Platform;

/// <summary>
/// ExpressVPN through its own command-line tool, <c>expressvpnctl</c> (checked against 14.3).
/// Reading the state and connecting use no admin rights; changing its settings would, so StreamWall
/// changes none. The tool's output is never logged.
/// <para>
/// Everything runs from ExpressVPN's own folder: a process keeps its working folder in use, and one
/// inherited from the installed StreamWall blocks every update for as long as that process lives.
/// </para>
/// </summary>
public sealed class ExpressVpnClient(IReadOnlyList<string>? folders = null) : IVpnClient
{
    private const string Tool = "expressvpnctl.exe";
    private const string AppName = "expressvpn-client";

    private readonly IReadOnlyList<string> _folders = folders ?? DefaultFolders();

    public bool IsInstalled => FindTool() is not null;

    public async Task EnsureRunningAsync(CancellationToken cancellationToken)
    {
        // Without its app running, ExpressVPN refuses to connect.
        string app = Path.Combine(Path.GetDirectoryName(RequireTool())!, AppName + ".exe");
        Process[] running = Process.GetProcessesByName(AppName);
        bool isRunning = running.Length > 0;
        foreach (Process p in running)
            p.Dispose();
        if (isRunning || !File.Exists(app))
            return;
        try
        {
            using Process? started = Process.Start(new ProcessStartInfo(app) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(app)! });
        }
        catch (Win32Exception)
        {
            throw new VpnClientException(VpnProblem.NotResponding, "the ExpressVPN app could not be started");
        }
        await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
    }

    public async IAsyncEnumerable<VpnReading> WatchAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using Process process = Start("monitor", "connectionstate");
        // Within Cancel() itself: when quitting, the finally below may never get to run.
        using CancellationTokenRegistration stop = cancellationToken.Register(() => Kill(process));
        try
        {
            _ = process.StandardError.ReadToEndAsync(CancellationToken.None);
            while (await process.StandardOutput.ReadLineAsync(cancellationToken) is { } line)
            {
                if (line.Trim().Length > 0)
                    yield return Parse(line);
            }
        }
        finally
        {
            Kill(process);
        }
    }

    public Task ConnectAsync(CancellationToken cancellationToken) => RunAsync("connect", cancellationToken);

    public Task DisconnectAsync(CancellationToken cancellationToken) => RunAsync("disconnect", cancellationToken);

    /// <summary>The states <c>expressvpnctl get --help</c> lists. A dropped tunnel counts as connecting.</summary>
    internal static VpnReading Parse(string line) => line.Trim() switch
    {
        "Connected" => VpnReading.Connected,
        "Connecting" or "Interrupted" or "Reconnecting" or "DisconnectingToReconnect" => VpnReading.Connecting,
        "Disconnecting" => VpnReading.Disconnecting,
        "Disconnected" => VpnReading.Disconnected,
        _ => VpnReading.Unknown,
    };

    internal static VpnProblem ProblemFrom(string output) =>
        output.Contains("not logged in", StringComparison.OrdinalIgnoreCase)
        || output.Contains("NotLoggedIn", StringComparison.OrdinalIgnoreCase)
        || output.Contains("requires a logged in account", StringComparison.OrdinalIgnoreCase)
            ? VpnProblem.NotSignedIn
            : VpnProblem.ConnectFailed;

    private async Task RunAsync(string command, CancellationToken cancellationToken)
    {
        using Process process = Start(command);
        try
        {
            Task<string> output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            Task<string> error = process.StandardError.ReadToEndAsync(cancellationToken);
            string text = await output + await error;
            await process.WaitForExitAsync(cancellationToken);
            if (process.ExitCode != 0)
            {
                throw new VpnClientException(ProblemFrom(text),
                    string.Create(CultureInfo.InvariantCulture, $"expressvpnctl {command} failed (exit code {process.ExitCode})"));
            }
        }
        finally
        {
            Kill(process);
        }
    }

    private Process Start(params string[] arguments)
    {
        string tool = RequireTool();
        var info = new ProcessStartInfo(tool, arguments)
        {
            WorkingDirectory = Path.GetDirectoryName(tool)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        try
        {
            return Process.Start(info) ?? throw new VpnClientException(VpnProblem.NotResponding, "expressvpnctl did not start");
        }
        catch (Win32Exception)
        {
            throw new VpnClientException(VpnProblem.NotResponding, "expressvpnctl could not be started");
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill();
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // Already gone.
        }
    }

    private string RequireTool() =>
        FindTool() ?? throw new VpnClientException(VpnProblem.NotResponding, "ExpressVPN is not installed");

    private string? FindTool() => _folders.Select(f => Path.Combine(f, Tool)).FirstOrDefault(File.Exists);

    /// <summary>14.x installs into Program Files; ExpressVPN's docs put older tools in "services".</summary>
    private static IReadOnlyList<string> DefaultFolders() =>
    [
        .. new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
            .Select(Environment.GetFolderPath)
            .Where(root => root.Length > 0)
            .SelectMany(root => new[] { Path.Combine(root, "ExpressVPN"), Path.Combine(root, "ExpressVPN", "services") }),
    ];
}
