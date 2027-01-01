using OpenDriverUpdater.Core.Discovery;
using OpenDriverUpdater.Infrastructure.Discovery;
using OpenDriverUpdater.Infrastructure.Install;
using Xunit;

namespace OpenDriverUpdater.Discovery.Tests;

public sealed class MacHomebrewCapabilityTests
{
    private const string ArmPath = "/opt/homebrew/bin/brew";
    private const string IntelPath = "/usr/local/bin/brew";
    private const string Apple = "/usr/sbin/softwareupdate";

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void ReportsOnlyStandardPathCandidatesWithUnknownStatus(bool arm, bool intel)
    {
        var checkedPaths = new List<string>();
        var report = MacHomebrewCapability.Describe(DiscoveryOs.MacOS, path =>
        {
            checkedPaths.Add(path);
            return (path == ArmPath && arm) || (path == IntelPath && intel);
        });
        Assert.Equal(new[] { ArmPath, IntelPath }, checkedPaths);
        Assert.NotNull(report);
        Assert.Contains("managed software; presence only", report);
        Assert.Contains("Automatic update query is not supported", report);
        Assert.Contains("No brew command was run", report);
        Assert.Contains("no package update status is known", report);
        Assert.DoesNotContain("up to date", report, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(arm, report.Contains(ArmPath, StringComparison.Ordinal));
        Assert.Equal(intel, report.Contains(IntelPath, StringComparison.Ordinal));
        if (!arm && !intel)
            Assert.Contains("custom prefixes not checked", report);
        else
            Assert.Contains("installation integrity not verified", report);
    }

    [Theory]
    [InlineData("Windows")]
    [InlineData("Linux")]
    [InlineData("Other")]
    public void NeverProbesBrewOnOtherPlatforms(string platform)
    {
        Assert.Null(MacHomebrewCapability.Describe(Enum.Parse<DiscoveryOs>(platform),
            _ => throw new InvalidOperationException("No path should be checked")));
    }

    [Fact]
    public async Task NormalMacDiscoveryUsesAppleOnlyEvenWithBothBrewCandidates()
    {
        var checkedPaths = new List<string>();
        var runner = new Runner();
        var providers = NativeDiscoveryProvider.Create(new(DiscoveryOs.MacOS, LinuxFamily.Unknown, ""),
            path => { checkedPaths.Add(path); return path is Apple or ArmPath or IntelPath; }, runner, true);
        Assert.Equal(new[] { Apple }, checkedPaths);
        Assert.Empty(runner.Calls);
        var result = await Assert.Single(providers).DiscoverAsync();
        Assert.Equal("Apple Software Update", result.Provider);
        Assert.Equal(UpdateDiscoveryKind.AppleSystem, result.Kind);
        Assert.Equal(UpdateDiscoveryStatus.Completed, result.Status);
        Assert.Contains("App Store and third-party managed software updates are outside this report", result.Note);
        var call = Assert.Single(runner.Calls);
        Assert.Equal(Apple, call.Path);
        Assert.Equal(new[] { "--list" }, call.Args);
    }

    [Fact]
    public async Task MissingAppleToolNeverReplacedByUnverifiedHomebrew()
    {
        var runner = new Runner();
        var provider = Assert.Single(NativeDiscoveryProvider.Create(new(DiscoveryOs.MacOS, LinuxFamily.Unknown, ""),
            path => path is ArmPath or IntelPath, runner));
        var report = await provider.DiscoverAsync();
        Assert.Equal(UpdateDiscoveryKind.AppleSystem, report.Kind);
        Assert.Equal(UpdateDiscoveryStatus.Unavailable, report.Status);
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task AppleFailureNeverReplacedByUnverifiedHomebrew()
    {
        var runner = new Runner { Response = new(1, "", "Synthetic Apple failure") };
        var provider = Assert.Single(NativeDiscoveryProvider.Create(new(DiscoveryOs.MacOS, LinuxFamily.Unknown, ""),
            _ => true, runner));
        var report = await provider.DiscoverAsync();
        Assert.Equal(UpdateDiscoveryStatus.Failed, report.Status);
        Assert.Empty(report.Output);
        Assert.Equal(Apple, Assert.Single(runner.Calls).Path);
    }

    private sealed class Runner : IProcessRunner
    {
        public ProcessRunResult Response { get; init; } = new(0, "Synthetic Apple update", "");
        public List<(string Path, string[] Args)> Calls { get; } = [];
        public Task<ProcessRunResult> RunAsync(string fileName, IReadOnlyList<string> arguments, TimeSpan? timeout,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls.Add((fileName, arguments.ToArray()));
            return Task.FromResult(Response);
        }
    }
}
