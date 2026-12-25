using OpenDriverUpdater.Core.Enums;
using OpenDriverUpdater.Core.Interfaces;
using OpenDriverUpdater.Core.Models;
using OpenDriverUpdater.Core.Services;
using Xunit;

namespace OpenDriverUpdater.Core.Tests;

public class DriverResolverServiceTests
{
    private sealed class StubLogger : ILoggerService
    {
        public void Info(string message, params object[] args) { }
        public void Warn(string message, params object[] args) { }
        public void Error(string message, Exception? ex = null, params object[] args) { }
        public void Debug(string message, params object[] args) { }
    }

    private sealed class StubDriverSource : IDriverSource
    {
        private readonly IReadOnlyList<CandidateDriver> _candidates;
        public SourceType SourceType => SourceType.MicrosoftCatalog;

        public StubDriverSource(params CandidateDriver[] candidates) => _candidates = candidates;

        public Task<IReadOnlyList<CandidateDriver>> SearchAsync(DeviceInfo device, CancellationToken cancellationToken = default)
            => Task.FromResult(_candidates);

        public Task<string?> ResolveDownloadUrlAsync(string sourceReference, CancellationToken cancellationToken = default)
            => Task.FromResult<string?>(null);
    }

    private static DriverResolverService CreateSut(params CandidateDriver[] candidates) =>
        new([new StubDriverSource(candidates)], new VersionComparerService(), new TrustEvaluatorService(), new StubLogger());

    [Fact]
    public async Task ResolveAsync_VirtualDevice_RecordsSkippedOutcome()
    {
        var sut = CreateSut();
        var device = new DeviceInfo
        {
            Id = @"ACPI\PNP0C02\0",
            Name = "Motherboard resources",
            HardwareIds = [@"ACPI\PNP0C02"],
            InstalledDriverVersion = "10.0.26100.1"
        };

        var recs = await sut.ResolveAsync([device]);

        Assert.Empty(recs);
        Assert.Equal(DeviceCheckOutcome.Skipped, sut.GetLastOutcome(device.Id));
    }

    [Fact]
    public async Task ResolveAsync_NoCandidates_RecordsNoCandidatesOutcome()
    {
        var sut = CreateSut();
        var device = new DeviceInfo
        {
            Id = @"USB\VID_1234&PID_5678\9&ABC&0",
            Name = "Realtek USB Audio",
            HardwareIds = [@"USB\VID_1234&PID_5678"],
            InstalledDriverVersion = "6.4.0.2443"
        };

        var recs = await sut.ResolveAsync([device]);

        Assert.Empty(recs);
        Assert.Equal(DeviceCheckOutcome.NoCandidates, sut.GetLastOutcome(device.Id));
    }

    [Fact]
    public async Task ResolveAsync_OnlyUntrustedCandidates_RecordsUntrustedOnlyOutcome()
    {
        var candidate = new CandidateDriver
        {
            Title = "Mismatched GPU Driver",
            Version = "32.0.16.2124",
            SourceType = SourceType.MicrosoftCatalog,
            SupportedHardwareIds = [@"PCI\VEN_10DE&DEV_9999"],
            MatchBasis = HardwareIdMatchBasis.QueryOnly
        };
        var sut = CreateSut(candidate);
        var device = new DeviceInfo
        {
            Id = @"PCI\VEN_10DE&DEV_2C05&SUBSYS_12345678\30B5FCC4332DB04800",
            Name = "NVIDIA GeForce RTX 5070 Ti",
            HardwareIds = [@"PCI\VEN_10DE&DEV_2C05&SUBSYS_12345678", @"PCI\VEN_10DE&DEV_2C05"],
            InstalledDriverVersion = "32.0.16.2101"
        };

        var recs = await sut.ResolveAsync([device]);

        Assert.Empty(recs);
        Assert.Equal(DeviceCheckOutcome.UntrustedOnly, sut.GetLastOutcome(device.Id));
    }

    [Fact]
    public async Task ResolveAsync_SameOrOlderCandidate_RecordsUpToDateOutcome()
    {
        var candidate = new CandidateDriver
        {
            Title = "NVIDIA Display 32.0.16.2101",
            Version = "32.0.16.2101",
            SourceType = SourceType.MicrosoftCatalog,
            SupportedHardwareIds = [@"PCI\VEN_10DE&DEV_2C05"],
            MatchBasis = HardwareIdMatchBasis.QueryOnly
        };
        var sut = CreateSut(candidate);
        var device = new DeviceInfo
        {
            Id = @"PCI\VEN_10DE&DEV_2C05\30B5FCC4332DB04800",
            Name = "NVIDIA GeForce RTX 5070 Ti",
            HardwareIds = [@"PCI\VEN_10DE&DEV_2C05"],
            InstalledDriverVersion = "32.0.16.2101"
        };

        var recs = await sut.ResolveAsync([device]);

        Assert.Empty(recs);
        Assert.Equal(DeviceCheckOutcome.UpToDate, sut.GetLastOutcome(device.Id));
    }

    [Fact]
    public async Task ResolveAsync_MultipleNewerCandidates_PicksHighestTrustThenVersionThenDate()
    {
        var older = new CandidateDriver
        {
            Title = "NVIDIA 32.0.16.2110",
            Version = "32.0.16.2110",
            ReleaseDate = new DateTime(2026, 10, 28),
            SourceType = SourceType.MicrosoftCatalog,
            SupportedHardwareIds = [@"PCI\VEN_10DE&DEV_2C05"],
            MatchBasis = HardwareIdMatchBasis.QueryOnly
        };
        var newerSameTrust = new CandidateDriver
        {
            Title = "NVIDIA 32.0.16.2124",
            Version = "32.0.16.2124",
            ReleaseDate = new DateTime(2026, 11, 12),
            SourceType = SourceType.MicrosoftCatalog,
            SupportedHardwareIds = [@"PCI\VEN_10DE&DEV_2C05"],
            MatchBasis = HardwareIdMatchBasis.QueryOnly
        };
        var sut = CreateSut(older, newerSameTrust);
        var device = new DeviceInfo
        {
            Id = @"PCI\VEN_10DE&DEV_2C05\30B5FCC4332DB04800",
            Name = "NVIDIA GeForce RTX 5070 Ti",
            HardwareIds = [@"PCI\VEN_10DE&DEV_2C05"],
            InstalledDriverVersion = "32.0.16.2101"
        };

        var recs = await sut.ResolveAsync([device]);

        var rec = Assert.Single(recs);
        Assert.Equal("32.0.16.2124", rec.CandidateVersion);
        Assert.Equal(DeviceCheckOutcome.UpdateAvailable, sut.GetLastOutcome(device.Id));
        var alt = Assert.Single(rec.Alternates);
        Assert.Equal("32.0.16.2110", alt.Version);
    }

    private sealed class CountingDriverSource : IDriverSource
    {
        public int SearchCalls { get; private set; }
        public SourceType SourceType => SourceType.MicrosoftCatalog;

        public Task<IReadOnlyList<CandidateDriver>> SearchAsync(DeviceInfo device, CancellationToken cancellationToken = default)
        {
            SearchCalls++;
            return Task.FromResult<IReadOnlyList<CandidateDriver>>([]);
        }

        public Task<string?> ResolveDownloadUrlAsync(string sourceReference, CancellationToken cancellationToken = default)
            => Task.FromResult<string?>(null);
    }

    [Theory]
    [InlineData("Microsoft", "Puerto raíz PCI Express", @"PCI\VEN_1022&DEV_14DD", @"PCI\CC_060400", true)]
    [InlineData("Microsoft", "Controladora estándar NVM Express", @"PCI\VEN_144D&DEV_A80A", @"PCI\CC_010802", true)]
    [InlineData("Microsoft", "Concentrador USB genérico", @"USB\VID_05E3&PID_0626", @"USB\Class_09", true)]
    [InlineData("Microsoft", "Dispositivo compuesto USB", @"USB\VID_19F7&PID_0003", @"USB\COMPOSITE", true)]
    [InlineData("Microsoft", "Generic USB Hub", @"USB\VID_1A40&PID_0801", "", true)]
    [InlineData("ASMedia", "Asmedia 116x SATA Controller", @"PCI\VEN_1B21&DEV_1064", @"PCI\CC_010601", false)]
    [InlineData("Realtek", "Generic USB Hub", @"USB\VID_0BDA&PID_5411", @"USB\Class_09", false)]
    public async Task ResolveAsync_InboxGenericDevices_SkippedOnlyForMicrosoft(
        string provider,
        string localizedName,
        string hardwareId,
        string compatibleId,
        bool expectedSkipped)
    {
        var source = new CountingDriverSource();
        var sut = new DriverResolverService([source], new VersionComparerService(), new TrustEvaluatorService(), new StubLogger());
        var device = new DeviceInfo
        {
            Id = $@"{hardwareId}\1&2&3",
            Name = localizedName,
            InstalledProvider = provider,
            HardwareIds = [hardwareId],
            CompatibleIds = string.IsNullOrEmpty(compatibleId) ? [] : [compatibleId],
            InstalledDriverVersion = "10.0.26100.1"
        };

        await sut.ResolveAsync([device]);

        if (expectedSkipped)
        {
            Assert.Equal(DeviceCheckOutcome.Skipped, sut.GetLastOutcome(device.Id));
            Assert.Equal(0, source.SearchCalls);
        }
        else
        {
            Assert.Equal(DeviceCheckOutcome.NoCandidates, sut.GetLastOutcome(device.Id));
            Assert.Equal(1, source.SearchCalls);
        }
    }

    [Fact]
    public async Task ResolveAsync_OlderReleaseDateThanInstalled_BlocksCrossBranchDowngrade()
    {
        var olderBranchCandidate = new CandidateDriver
        {
            Title = "Creative - MEDIA - 6.0.103.34",
            Version = "6.0.103.34",
            ReleaseDate = new DateTime(2017, 2, 7),
            SourceType = SourceType.MicrosoftCatalog,
            SupportedHardwareIds = [@"PCI\VEN_1102&DEV_0012&SUBSYS_00101102"],
            MatchBasis = HardwareIdMatchBasis.QueryOnly
        };
        var sut = CreateSut(olderBranchCandidate);
        var device = new DeviceInfo
        {
            Id = @"PCI\VEN_1102&DEV_0012&SUBSYS_00101102\6&21DBB1CF&0&00000011",
            Name = "Sound Blaster Audio Controller",
            HardwareIds = [@"PCI\VEN_1102&DEV_0012&SUBSYS_00101102"],
            InstalledDriverVersion = "6.0.102.78",
            InstalledDriverDate = new DateTime(2022, 1, 15)
        };

        var recs = await sut.ResolveAsync([device]);

        Assert.Empty(recs);
        Assert.Equal(DeviceCheckOutcome.UpToDate, sut.GetLastOutcome(device.Id));
    }

    [Fact]
    public async Task ResolveAsync_ReleaseDateWithinSevenDaysGrace_StillRecommendsUpdate()
    {
        var sameEraCandidate = new CandidateDriver
        {
            Title = "Creative - MEDIA - 6.0.103.34",
            Version = "6.0.103.34",
            ReleaseDate = new DateTime(2022, 1, 10),
            SourceType = SourceType.MicrosoftCatalog,
            SupportedHardwareIds = [@"PCI\VEN_1102&DEV_0012&SUBSYS_00101102"],
            MatchBasis = HardwareIdMatchBasis.QueryOnly
        };
        var sut = CreateSut(sameEraCandidate);
        var device = new DeviceInfo
        {
            Id = @"PCI\VEN_1102&DEV_0012&SUBSYS_00101102\6&21DBB1CF&0&00000011",
            Name = "Sound Blaster Audio Controller",
            HardwareIds = [@"PCI\VEN_1102&DEV_0012&SUBSYS_00101102"],
            InstalledDriverVersion = "6.0.102.78",
            InstalledDriverDate = new DateTime(2022, 1, 15)
        };

        var recs = await sut.ResolveAsync([device]);

        var rec = Assert.Single(recs);
        Assert.Equal("6.0.103.34", rec.CandidateVersion);
        Assert.Equal(DeviceCheckOutcome.UpdateAvailable, sut.GetLastOutcome(device.Id));
    }
}
