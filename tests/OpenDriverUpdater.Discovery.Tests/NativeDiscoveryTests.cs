using System.Text;
using OpenDriverUpdater.Core.Discovery;
using OpenDriverUpdater.Infrastructure.Discovery;
using OpenDriverUpdater.Infrastructure.Install;
using Xunit;

namespace OpenDriverUpdater.Discovery.Tests;

public sealed class NativeDiscoveryTests
{
    [Theory]
    [InlineData("ID=ubuntu\nID_LIKE=debian", "Debian")]
    [InlineData("ID=rocky\nID_LIKE=\"rhel fedora\"", "Fedora")]
    [InlineData("ID=opensuse-tumbleweed", "Suse")]
    [InlineData("ID=manjaro", "Arch")]
    [InlineData("ID=alpine", "Alpine")]
    [InlineData("ID=unknown\nID_LIKE=\"ubuntu debian\"", "Debian")]
    [InlineData("ID=unknown\nID_LIKE=\"debian arch\"", "Unknown")]
    [InlineData("ID=nixos", "Unknown")]
    [InlineData("ID=$(anything)\nOTHER=apt-get", "Unknown")]
    public void FamilyIsExplicitData(string source, string expected) =>
        Assert.Equal(expected, NativeDiscoveryPlatform.ReadFamily(source).ToString());

    [Theory]
    [InlineData("Debian", "/usr/bin/apt-get", "--simulate|--no-download|upgrade", 0)]
    [InlineData("Fedora", "/usr/bin/dnf", "--cacheonly|check-update", 100)]
    [InlineData("Fedora", "/usr/bin/dnf5", "--cacheonly|check-upgrade", 100)]
    [InlineData("Suse", "/usr/bin/zypper", "--non-interactive|--no-refresh|list-updates", 0)]
    [InlineData("Arch", "/usr/bin/pacman", "-Qu", 0)]
    [InlineData("Alpine", "/sbin/apk", "--no-network|version|-l|<", 0)]
    public async Task FamilyUsesOnlyFixedNativeReadCommand(string family, string executable, string args, int exit)
    {
        var runner = new FakeRunner(new(exit, "synthetic package output", ""));
        var provider = Assert.Single(NativeDiscoveryProvider.Create(new(DiscoveryOs.Linux,Enum.Parse<LinuxFamily>(family),""), p => p == executable, runner));
        Assert.True(provider.IsAvailable);
        var result = await provider.DiscoverAsync();
        Assert.Equal(UpdateDiscoveryKind.SystemPackage, result.Kind);
        Assert.Equal(UpdateDiscoveryStatus.Completed, result.Status);
        Assert.Equal("synthetic package output", result.Output);
        var call = Assert.Single(runner.Calls);
        Assert.Equal(executable, call.Executable); Assert.Equal(args.Split('|'), call.Args);
        Assert.Equal(TimeSpan.FromSeconds(45), call.Timeout);
    }

    [Fact] public async Task Dnf5PreferredAndNoWrongFamilyFallback()
    {
        var runner = new FakeRunner(new(100,"packages",""));
        var both = NativeDiscoveryProvider.Create(new(DiscoveryOs.Linux,LinuxFamily.Fedora,""), p => p is "/usr/bin/dnf" or "/usr/bin/dnf5", runner);
        await Assert.Single(both).DiscoverAsync();
        Assert.Equal("/usr/bin/dnf5", Assert.Single(runner.Calls).Executable);
        var unavailable = Assert.Single(NativeDiscoveryProvider.Create(new(DiscoveryOs.Linux,LinuxFamily.Debian,""), p => p == "/usr/bin/dnf5", runner));
        Assert.False(unavailable.IsAvailable);
        Assert.Equal(UpdateDiscoveryStatus.Unavailable,(await unavailable.DiscoverAsync()).Status);
        Assert.Single(runner.Calls);
    }

    [Fact] public async Task MacUsesOnlySoftwareUpdateListAndCategorizesSystem()
    {
        var runner = new FakeRunner(new(0,"Synthetic Apple update",""));
        var provider = Assert.Single(NativeDiscoveryProvider.Create(new(DiscoveryOs.MacOS,LinuxFamily.Unknown,""), p => p == "/usr/sbin/softwareupdate",runner,true));
        Assert.Equal(UpdateDiscoveryKind.AppleSystem,(await provider.DiscoverAsync()).Kind);
        Assert.Equal(new[]{"--list"},Assert.Single(runner.Calls).Args);
    }

    [Fact] public async Task WindowsUsesCachedWuaNoWingetOrInstall()
    {
        var runner = new FakeRunner(new(0,"Driver updates in cached search: 1\nSynthetic driver",""));
        var system = Path.GetFullPath("test-system");
        var exe = Path.Combine(system,"WindowsPowerShell","v1.0","powershell.exe");
        var provider = Assert.Single(NativeDiscoveryProvider.Create(new(DiscoveryOs.Windows,LinuxFamily.Unknown,system),p=>p==exe,runner));
        Assert.Equal(UpdateDiscoveryKind.Driver,(await provider.DiscoverAsync()).Kind);
        var call=Assert.Single(runner.Calls);
        Assert.Equal(exe,call.Executable);
        Assert.Equal(new[]{"-NoLogo","-NoProfile","-NonInteractive","-Command"},call.Args[..4]);
        Assert.Contains("$searcher.Online = $false", call.Args[4]);
        Assert.Contains("$searcher.CanAutomaticallyUpgradeService = $false",call.Args[4]);
        Assert.Contains("Type='Driver'",call.Args[4]);
        Assert.DoesNotContain("CreateUpdateInstaller",call.Args[4]);
        Assert.DoesNotContain("CreateUpdateDownloader",call.Args[4]);
        Assert.DoesNotContain("AcceptEula",call.Args[4]);
    }

    [Fact] public async Task FirmwareExplicitlyOptInAndDoesNotExposeIdentifiers()
    {
        var runner = new FakeRunner(new(0,"""{"Devices":[{"Name":"Synthetic firmware","DeviceId":"private-fixture-id","Serial":"private-fixture-serial","Releases":[{"Version":"2.1"}]}]}""",""));
        var platform=new NativeDiscoveryPlatform(DiscoveryOs.Linux,LinuxFamily.Debian,"");
        Assert.Single(NativeDiscoveryProvider.Create(platform,_=>true,runner));
        var provider=NativeDiscoveryProvider.Create(platform,p=>p=="/usr/bin/fwupdmgr",runner,true).Single(p=>p.Kind==UpdateDiscoveryKind.Firmware);
        var result=await provider.DiscoverAsync();
        Assert.Equal(UpdateDiscoveryStatus.Completed,result.Status);
        Assert.Equal("Synthetic firmware — 2.1",result.Output);
        var call=Assert.Single(runner.Calls);
        Assert.Equal(new[]{"--json","--no-metadata-check","--no-unreported-check","--no-reboot-check","--no-remote-check","get-updates"},call.Args);
    }

    [Fact] public async Task FirmwareNoActionAndMalformedOutputDiffer()
    {
        var platform=new NativeDiscoveryPlatform(DiscoveryOs.Linux,LinuxFamily.Unknown,"");
        foreach (var (native,status) in new[] {(new ProcessRunResult(2,"",""),UpdateDiscoveryStatus.Completed),
            (new ProcessRunResult(0,"unexpected",""),UpdateDiscoveryStatus.Partial)})
        {
            var provider=NativeDiscoveryProvider.Create(platform,p=>p=="/usr/bin/fwupdmgr",new FakeRunner(native),true).Last();
            Assert.Equal(status,(await provider.DiscoverAsync()).Status);
        }
    }

    [Theory]
    [InlineData(0, "", "Warning: cache unavailable")]
    [InlineData(100, "Synthetic package update", "Error: incomplete repository query")]
    public async Task AcceptedPackageExitWithDiagnosticsIsPartial(int code, string stdout, string stderr)
    {
        var platform = new NativeDiscoveryPlatform(DiscoveryOs.Linux, LinuxFamily.Fedora, "");
        var provider = Assert.Single(NativeDiscoveryProvider.Create(platform,
            p => p == "/usr/bin/dnf", new FakeRunner(new(code, stdout, stderr))));
        var result = await provider.DiscoverAsync();
        Assert.Equal(UpdateDiscoveryStatus.Partial, result.Status);
        Assert.Empty(result.Output);
        Assert.Contains("no update conclusion", result.Note);
    }

    [Theory]
    [InlineData(2, "")]
    [InlineData(0, "{\"Devices\":[]}")]
    public async Task FirmwareWithDiagnosticsNeverReportsNoAction(int code, string stdout)
    {
        var platform = new NativeDiscoveryPlatform(DiscoveryOs.Linux, LinuxFamily.Unknown, "");
        var provider = NativeDiscoveryProvider.Create(platform, p => p == "/usr/bin/fwupdmgr",
            new FakeRunner(new(code, stdout, "Private firmware diagnostic: device-id")), true).Last();
        var result = await provider.DiscoverAsync();
        Assert.Equal(UpdateDiscoveryStatus.Partial, result.Status);
        Assert.Empty(result.Output);
        Assert.Contains("no update conclusion", result.Note);
        Assert.DoesNotContain("device-id", result.Note);
    }

    [Fact] public async Task WhitespaceOnlyDiagnosticsDoNotInvalidateSuccessfulNativeQuery()
    {
        var platform = new NativeDiscoveryPlatform(DiscoveryOs.Linux, LinuxFamily.Fedora, "");
        var provider = Assert.Single(NativeDiscoveryProvider.Create(platform,
            p => p == "/usr/bin/dnf", new FakeRunner(new(100, "Synthetic update", " \r\n"))));
        var result = await provider.DiscoverAsync();
        Assert.Equal(UpdateDiscoveryStatus.Completed, result.Status);
        Assert.Equal("Synthetic update", result.Output);
    }

    [Fact] public async Task FailuresAndTruncationDoNotClaimCurrentSystem()
    {
        var platform=new NativeDiscoveryPlatform(DiscoveryOs.Linux,LinuxFamily.Fedora,"");
        foreach(var (native,status) in new[] {(new ProcessRunResult(1,"","private fixture"),UpdateDiscoveryStatus.Failed),
            (new ProcessRunResult(100,"truncated",""){OutputTruncated=true},UpdateDiscoveryStatus.Partial)})
        {
            var provider=Assert.Single(NativeDiscoveryProvider.Create(platform,p=>p=="/usr/bin/dnf",new FakeRunner(native)));
            var result=await provider.DiscoverAsync();
            Assert.Equal(status,result.Status);Assert.Empty(result.Output);Assert.Contains("no update conclusion",result.Note);
        }
    }

    [Fact] public async Task TerminalControlCharactersRemovedAndEmptyNoCurrentClaim()
    {
        var platform=new NativeDiscoveryPlatform(DiscoveryOs.Linux,LinuxFamily.Arch,"");
        var result=await Assert.Single(NativeDiscoveryProvider.Create(platform,p=>p=="/usr/bin/pacman",new FakeRunner(new(0,"pkg\u001b\u0007\u202e 1 -> 2","")))).DiscoverAsync();
        Assert.Equal("pkg 1 -> 2",result.Output);
        result=await Assert.Single(NativeDiscoveryProvider.Create(platform,p=>p=="/usr/bin/pacman",new FakeRunner(new(0,"","")))).DiscoverAsync();
        Assert.Contains("not proof",result.Output);
    }

    [Fact] public async Task CancellationBeforeAnyNativeCommandAndTimeoutFailsClosed()
    {
        var platform=new NativeDiscoveryPlatform(DiscoveryOs.MacOS,LinuxFamily.Unknown,"");
        var runner=new FakeRunner(new(0,"","")){ThrowTimeout=true};
        var provider=Assert.Single(NativeDiscoveryProvider.Create(platform,_=>true,runner));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>provider.DiscoverAsync(new CancellationToken(true)));
        Assert.Empty(runner.Calls);
        Assert.Equal(UpdateDiscoveryStatus.Failed,(await provider.DiscoverAsync()).Status);
        Assert.Single(runner.Calls);
    }

    [Fact] public async Task BoundedReaderDrainsSyntheticOutputAndPreservesCap()
    {
        using var stream=new MemoryStream(Encoding.UTF8.GetBytes(new string('x',10000)));
        using var reader=new StreamReader(stream);
        var result=await SystemProcessRunner.ReadOutputAsync(reader,32,CancellationToken.None);
        Assert.Equal(32,result.Text.Length);Assert.True(result.Truncated);Assert.Equal(stream.Length,stream.Position);
    }

    [Fact] public async Task BoundedTimeoutIncludesPipesHeldByExitedParentOnLinux()
    {
        // Synthetic child only; no package manager, network, driver or system mutation.
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh")) return;
        var runner = new SystemProcessRunner(Encoding.UTF8, maxOutputChars: 64, closeInput: true);
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        // The shell exits immediately, leaving a harmless sleep holding both pipes.
        await Assert.ThrowsAsync<TimeoutException>(() => runner.RunAsync("/bin/sh",
            ["-c", "sleep 3 & exit 0"], TimeSpan.FromMilliseconds(250), CancellationToken.None));
        Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(2.5), "Pipe draining exceeded the complete timeout.");
    }

    private sealed class FakeRunner(ProcessRunResult result) : IProcessRunner
    {
        public bool ThrowTimeout {get; init;}
        public List<(string Executable,string[] Args,TimeSpan? Timeout)> Calls {get;} = [];
        public Task<ProcessRunResult> RunAsync(string fileName,IReadOnlyList<string> arguments,TimeSpan? timeout,CancellationToken cancellationToken)
        {
            Calls.Add((fileName,arguments.ToArray(),timeout));
            if(ThrowTimeout) throw new TimeoutException();
            return Task.FromResult(result);
        }
    }
}
