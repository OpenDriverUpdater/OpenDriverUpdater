using System.ComponentModel;
using OpenDriverUpdater.Core.Interfaces;
using OpenDriverUpdater.Core.Models;
using OpenDriverUpdater.Infrastructure.Install;
using OpenDriverUpdater.Infrastructure.Software;
using Xunit;

namespace OpenDriverUpdater.Discovery.Tests;

public sealed class WindowsSoftwareFallbackTests
{
    private const string WingetPath = "fixture-winget.exe";
    private const string ListOutput =
        "Name      Id        Version Available Source\n" +
        "--------------------------------------------\n" +
        "Git       Git.Git   2.44.0  2.47.1    winget\n" +
        "7-Zip     7zip.7zip 24.08             winget\n";

    [Fact]
    public async Task ExistingWinGetOnlyInterfaceImplementerRemainsCompatible()
    {
        ISoftwareUpdateService service = new ExistingService();
        var snapshot = await service.GetInventoryAsync(false);
        Assert.Equal(SoftwareInventoryBackend.Winget, snapshot.Backend);
        Assert.Empty(snapshot.Apps);
    }

    [Fact]
    public async Task AvailableWingetRemainsPrimaryAndRefreshesOnlyWhenAsked()
    {
        var runner = new FakeRunner((_, args) => new(0, args[0] == "list" ? ListOutput : "", ""));
        var registryCalls = 0;
        var service = Create(runner, () => WingetPath, ct => { registryCalls++; return Inventory(); });
        var refresh = await service.GetInventoryAsync(false);
        Assert.Equal(SoftwareInventoryBackend.Winget, refresh.Backend);
        Assert.False(refresh.IsInventoryOnly);
        Assert.Equal(2, refresh.Apps.Count);
        Assert.True(refresh.Apps.Single(a => a.Id == "Git.Git").HasUpdate);
        var check = await service.GetInventoryAsync(true);
        Assert.Equal(SoftwareInventoryBackend.Winget, check.Backend);
        Assert.Equal(0, registryCalls);
        Assert.Equal(new[] { "list", "source", "list" }, runner.Calls.Select(c => c.Args[0]));
        Assert.All(runner.Calls, call => Assert.Equal(WingetPath, call.Path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingWingetUsesReadOnlyInventoryEvenOnCheckForUpdates(bool refresh)
    {
        var runner = new FakeRunner((_, _) => throw new Exception("must never spawn"));
        var service = Create(runner, () => null, _ => Inventory());
        var result = await service.GetInventoryAsync(refresh);
        Assert.True(result.IsInventoryOnly);
        var app = Assert.Single(result.Apps);
        Assert.True(app.InventoryOnly);
        Assert.False(app.IsTracked);
        Assert.False(app.HasUpdate);
        Assert.Null(app.Source);
        Assert.Null(app.AvailableVersion);
        Assert.Contains("Update availability is unknown", result.InventoryOnlyMessage);
        Assert.DoesNotContain("up to date", result.InventoryOnlyMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(runner.Calls);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ActualMissingExecutableLaunchFallsBackOnlyForKnownNativeCodes(int code)
    {
        var runner = new FakeRunner((_, _) => throw new Win32Exception(code));
        var service = Create(runner, () => WingetPath, _ => Inventory());
        Assert.True((await service.GetInventoryAsync(false)).IsInventoryOnly);
        Assert.Single(runner.Calls);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task MissingExecutableDuringRefreshFallsBackBeforeList(int code)
    {
        var runner = new FakeRunner((_, args) => args[0] == "source"
            ? throw new Win32Exception(code)
            : throw new InvalidOperationException("list must not run"));
        var service = Create(runner, () => WingetPath, _ => Inventory());
        Assert.True((await service.GetInventoryAsync(true)).IsInventoryOnly);
        Assert.Equal("source", Assert.Single(runner.Calls).Args[0]);
    }

    [Fact]
    public async Task MissingExecutableAtDelegatedResolutionFallsBackWithoutLaunch()
    {
        var runner = new FakeRunner((_, _) => throw new InvalidOperationException("must not launch"));
        var resolutions = 0;
        var service = Create(runner, () => ++resolutions == 1 ? WingetPath : null, _ => Inventory());
        Assert.True((await service.GetInventoryAsync(true)).IsInventoryOnly);
        Assert.Equal(2, resolutions);
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task RefreshAccessDeniedDoesNotSelectRegistry()
    {
        var runner = new FakeRunner((_, args) => args[0] == "source"
            ? throw new Win32Exception(5) : new(0, ListOutput, ""));
        var service = Create(runner, () => WingetPath, _ => throw new Exception("must not fallback"));
        Assert.Equal(SoftwareInventoryBackend.Winget, (await service.GetInventoryAsync(true)).Backend);
        Assert.Equal(new[] { "source", "list" }, runner.Calls.Select(c => c.Args[0]));
    }

    [Fact]
    public async Task RefreshCancellationDoesNotSelectRegistry()
    {
        var runner = new FakeRunner((_, _) => throw new OperationCanceledException());
        var service = Create(runner, () => WingetPath, _ => throw new Exception("must not fallback"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.GetInventoryAsync(true));
        Assert.Equal("source", Assert.Single(runner.Calls).Args[0]);
    }

    [Fact]
    public async Task OrdinaryWingetFailureDoesNotSwitchProvider()
    {
        var runner = new FakeRunner((_, _) => new(unchecked((int)0x8A15000F), "", "synthetic network failure"));
        var service = Create(runner, () => WingetPath, _ => throw new Exception("must not fallback"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetInventoryAsync(false));
        Assert.Single(runner.Calls);
    }

    [Fact]
    public async Task PartialWingetSourceResultsStillUseWinget()
    {
        var runner = new FakeRunner((_, _) => new(unchecked((int)0x8A15000F), ListOutput, "synthetic source failure"));
        var service = Create(runner, () => WingetPath, _ => throw new Exception("must not fallback"));
        var result = await service.GetInventoryAsync(false);
        Assert.Equal(SoftwareInventoryBackend.Winget, result.Backend);
        Assert.Equal(2, result.Apps.Count);
    }

    [Fact]
    public async Task AccessDeniedIsNotMissing()
    {
        var runner = new FakeRunner((_, _) => throw new Win32Exception(5));
        var service = Create(runner, () => WingetPath, _ => throw new Exception("must not fallback"));
        await Assert.ThrowsAsync<Win32Exception>(() => service.GetInventoryAsync(false));
    }

    [Fact]
    public async Task RegistryRowsCannotUpgradeEvenIfWingetReappearsOrFieldsTampered()
    {
        string? path = null;
        var runner = new FakeRunner((_, _) => throw new Exception("must not spawn"));
        var service = Create(runner, () => path, _ => Inventory());
        var app = Assert.Single((await service.GetInventoryAsync(false)).Apps);
        // These fields are mutable in the existing model; inventory restriction is not.
        app.Source = "winget";
        app.AvailableVersion = "999";
        path = WingetPath;
        Assert.False(app.HasUpdate);
        Assert.False(app.IsTracked);
        Assert.False((await service.UpdateAsync(app)).Success);
        var forged = new InstalledApp { Id = app.Id, Name = app.Name, Source = "winget", AvailableVersion = "999" };
        Assert.False((await service.UpdateAsync(forged)).Success);
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task ExistingWingetUpgradeRetainsExactCommandAndMissingLaterDoesNotTryAlternative()
    {
        var runner = new FakeRunner((_, _) => new(0,"Synthetic success",""));
        string? path = WingetPath;
        var service = Create(runner, () => path, _ => throw new Exception("no alternative install"));
        var app = new InstalledApp { Id = "Git.Git", Name = "Git", Source = "winget", AvailableVersion = "2.0" };
        Assert.True((await service.UpdateAsync(app)).Success);
        Assert.Equal(new[] { "upgrade", "--id", "Git.Git", "--exact", "--source", "winget" },
            Assert.Single(runner.Calls).Args.Take(6));
        path = null;
        Assert.False((await service.UpdateAsync(app)).Success);
        Assert.Single(runner.Calls);
    }

    [Fact]
    public async Task CancellationNeverTriggersInventoryOrUpgrade()
    {
        var runner = new FakeRunner((_, _) => throw new Exception("must not spawn"));
        var service = Create(runner, () => null, _ => throw new Exception("must not read"));
        var ct = new CancellationToken(true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.GetInventoryAsync(false, ct));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.UpdateAsync(new InstalledApp(), ct));
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public void RegistryPreservesDistinctViewsAndDeduplicatesSameRegistration()
    {
        var rows = new[] {
            new RegistryProgramEntry("Machine","64","fixture-key","App\u001b","2.0"),
            new RegistryProgramEntry("Machine","32","fixture-key","App","2.0"),
            new RegistryProgramEntry("Machine","32","FIXTURE-KEY","App","2.0"),
            new RegistryProgramEntry("Machine","32","fixture-other-key","App","2.0"),
            new RegistryProgramEntry("CurrentUser","64","fixture-key","App","2.0"),
            new RegistryProgramEntry("Machine","32","fixture-version","Different",null),
            new RegistryProgramEntry("Machine","64","fixture-hidden","Hidden","1",true),
            new RegistryProgramEntry("Machine","64","fixture-blank","  ","1")
        };
        var result = WindowsRegistrySoftwareInventory.Build(rows);
        Assert.Equal(5, result.Apps.Count);
        Assert.Equal(4, result.Apps.Count(a => a.Name == "App"));
        Assert.Null(result.Apps.Single(a => a.Name == "Different").InstalledVersion);
        Assert.Equal(5, result.Apps.Select(a => a.Id).Distinct().Count());
        Assert.All(result.Apps, app =>
        {
            Assert.StartsWith("arp:",app.Id);
            Assert.DoesNotContain("fixture",app.Id);
            Assert.True(app.InventoryOnly);
            Assert.Null(app.LogoPath);
            Assert.False(app.HasUpdate);
            Assert.False(app.IsTracked);
        });
        Assert.Equal(result.Apps.Select(a => a.Id), WindowsRegistrySoftwareInventory.Build(rows).Apps.Select(a => a.Id));
    }

    [Fact]
    public void RegistrySnapshotRejectsOrdinaryWingetRows()
    {
        var update = new InstalledApp { Id = "Git.Git", Name = "Git", Source = "winget", AvailableVersion = "2.0" };
        Assert.Throws<ArgumentException>(() =>
            new SoftwareInventorySnapshot([update], SoftwareInventoryBackend.WindowsRegistry));
        Assert.True(Assert.Single(new SoftwareInventorySnapshot([update], SoftwareInventoryBackend.Winget).Apps).HasUpdate);
    }

    [Fact]
    public void RegistrySnapshotMembershipCannotBeChangedAfterValidation()
    {
        var rows = new List<InstalledApp> { new() { Id = "arp:fixture", InventoryOnly = true } };
        var snapshot = new SoftwareInventorySnapshot(rows, SoftwareInventoryBackend.WindowsRegistry);
        rows[0] = new() { Id = "Git.Git", Source = "winget", AvailableVersion = "2.0" };
        Assert.True(Assert.Single(snapshot.Apps).InventoryOnly);
        Assert.Throws<NotSupportedException>(() => ((IList<InstalledApp>)snapshot.Apps)[0] = rows[0]);
    }

    [Fact]
    public void EmptyPartialInventoryStillReportsUnknownNotAllAppsCurrent()
    {
        var result = WindowsRegistrySoftwareInventory.Build([], partial: true);
        Assert.True(result.IsInventoryOnly);
        Assert.True(result.IsPartial);
        Assert.Empty(result.Apps);
        Assert.Contains("incomplete",result.InventoryOnlyMessage);
        Assert.Contains("availability is unknown",result.InventoryOnlyMessage);
    }

    [Fact]
    public void InventoryCapReportsPartial()
    {
        var rows = Enumerable.Range(0,10001).Select(i =>
            new RegistryProgramEntry("Machine","64","key-"+i,"App-"+i,"1.0"));
        var result = WindowsRegistrySoftwareInventory.Build(rows);
        Assert.Equal(10000,result.Apps.Count);
        Assert.True(result.IsPartial);
    }

    private static Task<SoftwareInventorySnapshot> Inventory() =>
        Task.FromResult(WindowsRegistrySoftwareInventory.Build([new("Machine","64","fixture","Synthetic","1.0")]));

    private static WindowsSoftwareUpdateService Create(FakeRunner runner, Func<string?> resolve,
        Func<CancellationToken,Task<SoftwareInventorySnapshot>> read) =>
        new(new WingetSoftwareUpdateService(new SilentLogger(),runner,resolve),resolve,read);

    private sealed class FakeRunner(Func<string,IReadOnlyList<string>,ProcessRunResult> handler) : IProcessRunner
    {
        public List<(string Path,string[] Args)> Calls {get;} = [];
        public Task<ProcessRunResult> RunAsync(string fileName,IReadOnlyList<string> arguments,TimeSpan? timeout,CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Calls.Add((fileName,arguments.ToArray()));
            return Task.FromResult(handler(fileName,arguments));
        }
    }

    private sealed class ExistingService : ISoftwareUpdateService
    {
        public Task<IReadOnlyList<InstalledApp>> GetInstalledAppsAsync(bool refreshSources, CancellationToken cancellationToken=default)
            => Task.FromResult<IReadOnlyList<InstalledApp>>([]);
        public Task<SoftwareUpdateResult> UpdateAsync(InstalledApp app,CancellationToken cancellationToken=default)
            => throw new InvalidOperationException("No update in compatibility fixture");
    }

    private sealed class SilentLogger : ILoggerService
    {
        public void Info(string message,params object[] args) {}
        public void Warn(string message,params object[] args) {}
        public void Error(string message,Exception? ex=null,params object[] args) {}
        public void Debug(string message,params object[] args) {}
    }
}
