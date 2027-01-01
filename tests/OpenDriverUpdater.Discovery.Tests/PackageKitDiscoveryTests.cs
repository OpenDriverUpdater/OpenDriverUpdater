using System.ComponentModel;
using System.Text;
using OpenDriverUpdater.Core.Discovery;
using OpenDriverUpdater.Infrastructure.Discovery;
using OpenDriverUpdater.Infrastructure.Install;
using Xunit;

namespace OpenDriverUpdater.Discovery.Tests;

public sealed class PackageKitDiscoveryTests
{
    private const string PackageKit = "/usr/bin/pkcon";
    private const string Apt = "/usr/bin/apt-get";
    private const string Roles = "cancel\nget-packages\nget-updates\nsearch-name\n";
    private static readonly ProcessRunResult Success = new(0, "Getting updates\nResults:\nSecurity pkg-2.0\n", "");

    [Theory]
    [InlineData("Debian", Apt)]
    [InlineData("Fedora", "/usr/bin/dnf5")]
    [InlineData("Suse", "/usr/bin/zypper")]
    [InlineData("Arch", "/usr/bin/pacman")]
    [InlineData("Alpine", "/sbin/apk")]
    [InlineData("Unknown", "/unused")]
    public async Task CommonProviderWinsForEveryFamilyWithoutSecondUpdateQuery(string family, string native)
    {
        var runner = new Runner((_, args) => args.Last() == "get-roles" ? new(0, Roles, "") : Success);
        var provider = Assert.Single(NativeDiscoveryProvider.Create(
            new(DiscoveryOs.Linux, Enum.Parse<LinuxFamily>(family), ""), p => p == PackageKit || p == native, runner));
        Assert.True(provider.IsAvailable);
        Assert.Contains("PackageKit", provider.Name);
        Assert.Empty(runner.Calls); // --providers is capability-only.
        var result = await provider.DiscoverAsync();
        Assert.Equal("PackageKit", result.Provider);
        Assert.Equal(UpdateDiscoveryKind.SystemPackage, result.Kind);
        Assert.Equal(UpdateDiscoveryStatus.Completed, result.Status);
        Assert.Contains("may contact repositories", result.Note);
        Assert.Contains("not a driver-matching result", result.Note, StringComparison.OrdinalIgnoreCase);
        Assert.Collection(runner.Calls,
            c => { Assert.Equal(PackageKit, c.Path); Assert.Equal(new[] { "--plain", "get-roles" }, c.Args); Assert.Equal(TimeSpan.FromSeconds(15), c.Timeout); },
            c => { Assert.Equal(PackageKit, c.Path); Assert.Equal(new[] { "--plain", "--background", "--cache-age=-1", "get-updates" }, c.Args); Assert.Equal(TimeSpan.FromSeconds(45), c.Timeout); });
        Assert.All(runner.Calls, c =>
        {
            Assert.DoesNotContain("--noninteractive", c.Args);
            Assert.DoesNotContain("refresh", c.Args);
            Assert.DoesNotContain("update", c.Args);
            Assert.DoesNotContain("install", c.Args);
            Assert.DoesNotContain("--only-download", c.Args);
        });
    }

    [Fact]
    public async Task UnsupportedRoleFallsBackWithReasonWithoutPackageKitUpdateQuery()
    {
        var runner = new Runner((path, _) => path == PackageKit
            ? new(0, "get-packages\nsearch-name\n", "") : new(0, "Native cached result", ""));
        var result = await Provider(runner).DiscoverAsync();
        Assert.Equal(UpdateDiscoveryStatus.Completed, result.Status);
        Assert.Equal("APT cached upgrade simulation", result.Provider);
        Assert.Contains("does not advertise", result.Note);
        Assert.Contains("Native family fallback", result.Note);
        Assert.Equal(new[] { PackageKit, Apt }, runner.Calls.Select(c => c.Path));
    }

    [Fact]
    public async Task UnsupportedRoleWithNoFamilyProviderRemainsUnavailable()
    {
        var runner = new Runner((_, _) => new(0, "get-packages\n", ""));
        var result = await Assert.Single(NativeDiscoveryProvider.Create(
            new(DiscoveryOs.Linux, LinuxFamily.Unknown, ""), p => p == PackageKit, runner)).DiscoverAsync();
        Assert.Equal(UpdateDiscoveryStatus.Unavailable, result.Status);
        Assert.Contains("does not advertise", result.Note);
        Assert.Single(runner.Calls);
    }

    [Fact]
    public async Task ExplicitMissingServiceFallsBackButOtherSetupErrorsDoNot()
    {
        var runner = new Runner((path, _) => path == PackageKit
            ? new(6, "Failed to contact PackageKit: GDBus.Error:org.freedesktop.DBus.Error.ServiceUnknown: missing", "")
            : new(0, "Synthetic native cached result", ""));
        Assert.Equal(UpdateDiscoveryStatus.Completed, (await Provider(runner).DiscoverAsync()).Status);
        Assert.Equal(new[] { PackageKit, Apt }, runner.Calls.Select(c => c.Path));
        runner = new Runner((_, _) => new(6, "Failed to contact PackageKit: access denied", ""));
        Assert.Equal(UpdateDiscoveryStatus.Failed, (await Provider(runner).DiscoverAsync()).Status);
        Assert.Single(runner.Calls);
    }

    [Fact]
    public async Task DisappearedNativeExecutableAllowsFallbackButAccessDeniedDoesNot()
    {
        var runner = new Runner((path, _) => path == PackageKit ? throw new Win32Exception(2) : new(0, "Native synthetic", ""));
        Assert.Equal(UpdateDiscoveryStatus.Completed, (await Provider(runner).DiscoverAsync()).Status);
        Assert.Equal(new[] { PackageKit, Apt }, runner.Calls.Select(c => c.Path));
        runner = new Runner((_, _) => throw new Win32Exception(13));
        Assert.Equal(UpdateDiscoveryStatus.Failed, (await Provider(runner).DiscoverAsync()).Status);
        Assert.Single(runner.Calls);
    }

    [Theory]
    [InlineData("")]
    [InlineData("unexpected output")]
    [InlineData("get-updates-extra\nget-packages")]
    [InlineData("get-packages\nunknown-future-role")]
    [InlineData("not-get-updates")]
    public async Task AmbiguousRolesNeverAssumedUnsupported(string text)
    {
        var runner = new Runner((_, _) => new(0, text, ""));
        var result = await Provider(runner).DiscoverAsync();
        Assert.Equal(UpdateDiscoveryStatus.Partial, result.Status);
        Assert.Empty(result.Output);
        Assert.Single(runner.Calls);
    }

    [Fact]
    public async Task TruncatedOrDiagnosticRoleProbeIsPartial()
    {
        foreach (var native in new[] { new ProcessRunResult(0, Roles, "") { OutputTruncated = true },
            new ProcessRunResult(0, Roles, "warning") })
        {
            var runner = new Runner((_, _) => native);
            Assert.Equal(UpdateDiscoveryStatus.Partial, (await Provider(runner).DiscoverAsync()).Status);
            Assert.Single(runner.Calls);
        }
    }

    [Theory]
    [InlineData(5, "Fatal error: missing repository", "", UpdateDiscoveryStatus.Failed)]
    [InlineData(7, "The transaction failed: busy", "", UpdateDiscoveryStatus.Failed)]
    [InlineData(0, "The transaction failed: not-supported", "", UpdateDiscoveryStatus.Partial)]
    [InlineData(0, "Results:\n", "warning", UpdateDiscoveryStatus.Partial)]
    [InlineData(0, "", "", UpdateDiscoveryStatus.Partial)]
    [InlineData(0, "Results:\n", "", UpdateDiscoveryStatus.Partial)]
    [InlineData(5, "Results:\nSecurity pkg-2.0\nThere are no updates available at this time.", "", UpdateDiscoveryStatus.Failed)]
    [InlineData(0, "Results:\nDo you accept this signature? [N/y]", "", UpdateDiscoveryStatus.Partial)]
    public async Task UpdateFailureOrAmbiguityNeverTriggersFallbackOrClaimsCurrent(int code, string output, string error,
        UpdateDiscoveryStatus expected)
    {
        var runner = new Runner((_, args) => args.Last() == "get-roles" ? new(0, Roles, "") : new(code, output, error));
        var result = await Provider(runner).DiscoverAsync();
        Assert.Equal(expected, result.Status);
        Assert.Empty(result.Output);
        Assert.All(runner.Calls, c => Assert.Equal(PackageKit, c.Path));
        Assert.Equal(2, runner.Calls.Count);
    }

    [Fact]
    public async Task ExactNoUpdatesMarkerIsLimitedMetadataResultNotCurrentSystem()
    {
        var runner = new Runner((_, args) => args.Last() == "get-roles" ? new(0, Roles, "") :
            new(5, "Getting updates\nResults:\nThere are no updates available at this time.\n", ""));
        var result = await Provider(runner).DiscoverAsync();
        Assert.Equal(UpdateDiscoveryStatus.Completed, result.Status);
        Assert.Contains("not proof the system is current", result.Output);
        Assert.Equal(2, runner.Calls.Count);
    }

    [Fact]
    public async Task TruncatedUpdateDoesNotReturnPartialRowsAsComplete()
    {
        var runner = new Runner((_, args) => args.Last() == "get-roles" ? new(0, Roles, "") : Success with { OutputTruncated = true });
        Assert.Equal(UpdateDiscoveryStatus.Partial, (await Provider(runner).DiscoverAsync()).Status);
        Assert.Equal(2, runner.Calls.Count);
    }

    [Fact]
    public async Task CancellationAndTimeoutStopWithoutFallback()
    {
        var runner = new Runner((_, _) => throw new TimeoutException());
        var provider = Provider(runner);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.DiscoverAsync(new(true)));
        Assert.Empty(runner.Calls);
        Assert.Equal(UpdateDiscoveryStatus.Failed, (await provider.DiscoverAsync()).Status);
        Assert.Single(runner.Calls);
        runner = new Runner((_, args) => args.Last() == "get-roles" ? new(0, Roles, "") : throw new TimeoutException());
        Assert.Equal(UpdateDiscoveryStatus.Failed, (await Provider(runner).DiscoverAsync()).Status);
        Assert.Equal(2, runner.Calls.Count);
    }

    [Fact]
    public async Task CancellationBetweenRoleProbeAndUpdateNeverStartsUpdate()
    {
        using var cts = new CancellationTokenSource();
        var runner = new Runner((_, _) => { cts.Cancel(); return new(0, Roles, ""); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Provider(runner).DiscoverAsync(cts.Token));
        Assert.Single(runner.Calls);
    }

    [Fact]
    public void NativePathTrustRejectsArbitraryExecutables()
    {
        Assert.False(PackageKitDiscovery.IsSystemTool("/bin/sh"));
        Assert.False(PackageKitDiscovery.IsSystemTool("/tmp/pkcon"));
        Assert.False(PackageKitDiscovery.IsSystemTool("pkcon"));
    }

    [Fact]
    public async Task OnlyStandardPackageKitPathsAreProbedAndFirmwareRemainsSeparate()
    {
        var runner = new Runner((_, _) => Success);
        var inspected = new List<string>();
        var providers = NativeDiscoveryProvider.Create(new(DiscoveryOs.Linux, LinuxFamily.Debian, ""),
            p => p == Apt || p == "/usr/bin/fwupdmgr", runner, true,
            packageKitExists: p => { inspected.Add(p); return false; });
        Assert.Equal(new[] { "/usr/bin/pkcon", "/bin/pkcon" }, inspected);
        Assert.Equal(2, providers.Count);
        Assert.Contains("APT", providers[0].Name);
        Assert.Equal(UpdateDiscoveryKind.Firmware, providers[1].Kind);
        Assert.Empty(runner.Calls);
        await providers[0].DiscoverAsync();
        Assert.Equal(Apt, Assert.Single(runner.Calls).Path);
    }

    [Fact]
    public async Task DedicatedRunnerRemovesProxyOnlyFromChildEnvironmentAndClosesInput()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh")) return;
        var environment = new Dictionary<string,string> { ["http_proxy"] = "fixture", ["ftp_proxy"] = "fixture", ["ODU_FIXTURE_KEEP"] = "yes" };
        var runner = new SystemProcessRunner(Encoding.UTF8, environment, maxOutputChars: 64,
            closeInput: true, unsetEnvironment: PackageKitDiscovery.ProxyVariables);
        var result = await runner.RunAsync("/bin/sh",
            ["-c", "if read input; then exit 9; fi; printf '%s|%s|%s' \"${http_proxy-unset}\" \"${ftp_proxy-unset}\" \"$ODU_FIXTURE_KEEP\""],
            TimeSpan.FromSeconds(3), CancellationToken.None);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("unset|unset|yes", result.StdOut);
    }

    private static IUpdateDiscoveryProvider Provider(Runner runner) => Assert.Single(NativeDiscoveryProvider.Create(
        new(DiscoveryOs.Linux, LinuxFamily.Debian, ""), p => p is PackageKit or Apt, runner));

    private sealed class Runner(Func<string, IReadOnlyList<string>, ProcessRunResult> response) : IProcessRunner
    {
        public List<(string Path,string[] Args,TimeSpan? Timeout)> Calls { get; } = [];
        public Task<ProcessRunResult> RunAsync(string fileName, IReadOnlyList<string> arguments, TimeSpan? timeout,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls.Add((fileName, arguments.ToArray(), timeout));
            return Task.FromResult(response(fileName, arguments));
        }
    }
}
